// NautilusShellExt.dll - puts "Nautilus Tools" in Windows 11's main (modern) right-click menu.
//
// Windows 11 only shows commands from apps with a package identity in its main right-click menu, and only through a COM
// class implementing IExplorerCommand. Nautilus registers this DLL with a small unsigned "sparse" package
// (Nautilus2027\Shell\ShellModernMenu.cs); Explorer runs it in a dllhost.exe surrogate.
//
// It has no menu of its own: it shows the entries Nautilus already wrote for the classic menu
//   HKCU\Software\Classes\SystemFileAssociations\<.ext>\shell\Nautilus2027.Tools\shell\<NN_id>   (MUIVerb, command)
//   HKCU\Software\Classes\Directory\shell\Nautilus2027.Tools\shell\<NN_id>                        (folders)
// so both menus always match, and a menu removed or moved by Nautilus is removed / moved here too.
//
// It also exports NautilusCreatePackage, which Nautilus uses to build that package with Windows' own packaging API.
//
// Build (either):
//   x86_64-w64-mingw32-g++ -O2 -std=c++17 -shared -static -municode -o NautilusShellExt.dll NautilusShellExt.cpp NautilusShellExt.def -lole32 -loleaut32 -lshell32 -lshlwapi -luuid -luser32 -lurlmon -ladvapi32
//   cl /O2 /LD /EHsc /std:c++17 NautilusShellExt.cpp /link /DEF:NautilusShellExt.def ole32.lib shell32.lib shlwapi.lib urlmon.lib advapi32.lib user32.lib

#include <windows.h>
#include <shobjidl.h>
#include <shlwapi.h>
#include <urlmon.h>
#include <algorithm>
#include <string>
#include <vector>
#include <new>

// {A3C5E9B1-4D2F-4E8A-9B61-5F7C2D8E1A47}: also in Shell\ShellModernMenu.cs
static const CLSID CLSID_NautilusTools = { 0xa3c5e9b1, 0x4d2f, 0x4e8a, { 0x9b, 0x61, 0x5f, 0x7c, 0x2d, 0x8e, 0x1a, 0x47 } };

static long g_objects = 0;
static long g_locks = 0;

static const wchar_t* const kClasses = L"Software\\Classes\\";
static const wchar_t* const kVerb = L"\\shell\\Nautilus2027.Tools";
static const wchar_t* const kConfig = L"Software\\Nautilus2027\\ShellMenu";

// ----------------------------------------------------------------------------------------------- the classic menu's entries

struct Entry
{
    std::wstring key;       // e.g. 01_m.glb (sorts like Explorer sorts the classic menu)
    std::wstring title;     // MUIVerb
    std::wstring command;   // "...NautilusShell.exe" --shell m.glb "%1"
    DWORD flags = 0;        // CommandFlags: 0x20 separator before
    std::wstring show;      // NautilusShow: only for some contents ("plain", "encrypted", "plain:TEXT"); empty = always
};

static std::wstring ReadString(HKEY key, const wchar_t* sub, const wchar_t* value)
{
    wchar_t buf[4096];
    DWORD size = sizeof(buf);
    if (RegGetValueW(key, sub, value, RRF_RT_REG_SZ | RRF_RT_REG_EXPAND_SZ, nullptr, buf, &size) == ERROR_SUCCESS) return buf;
    return L"";
}

// Under Software\Classes: "Directory" for a folder, "SystemFileAssociations\.ext" for a file.
static bool TypeKeyFor(const std::wstring& path, std::wstring& typeKey)
{
    DWORD attr = GetFileAttributesW(path.c_str());
    if (attr == INVALID_FILE_ATTRIBUTES) return false;
    if (attr & FILE_ATTRIBUTE_DIRECTORY)
    {
        typeKey = L"Directory";
        return true;
    }
    const wchar_t* ext = PathFindExtensionW(path.c_str());
    if (!ext || !*ext) return false;
    typeKey = std::wstring(L"SystemFileAssociations\\") + ext;   // the registry ignores case
    return true;
}

static std::vector<Entry> ReadEntries(const std::wstring& typeKey, std::wstring* icon)
{
    std::vector<Entry> out;
    std::wstring base = std::wstring(kClasses) + typeKey + kVerb;
    HKEY root = nullptr;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, base.c_str(), 0, KEY_READ, &root) != ERROR_SUCCESS) return out;
    if (icon) *icon = ReadString(root, nullptr, L"Icon");

    HKEY shell = nullptr;
    if (RegOpenKeyExW(root, L"shell", 0, KEY_READ, &shell) == ERROR_SUCCESS)
    {
        std::vector<std::wstring> names;
        for (DWORD i = 0;; i++)
        {
            wchar_t name[256];
            DWORD len = 256;
            if (RegEnumKeyExW(shell, i, name, &len, nullptr, nullptr, nullptr, nullptr) != ERROR_SUCCESS) break;
            names.push_back(name);
        }
        std::sort(names.begin(), names.end(), [](const std::wstring& a, const std::wstring& b) { return _wcsicmp(a.c_str(), b.c_str()) < 0; });
        for (const auto& n : names)
        {
            Entry e;
            e.key = n;
            e.title = ReadString(shell, n.c_str(), L"MUIVerb");
            e.command = ReadString(shell, (n + L"\\command").c_str(), nullptr);
            DWORD flags = 0, size = sizeof(flags);
            if (RegGetValueW(shell, n.c_str(), L"CommandFlags", RRF_RT_REG_DWORD, nullptr, &flags, &size) == ERROR_SUCCESS) e.flags = flags;
            e.show = ReadString(shell, n.c_str(), L"NautilusShow");
            if (!e.title.empty() && !e.command.empty()) out.push_back(e);
        }
        RegCloseKey(shell);
    }
    RegCloseKey(root);
    return out;
}

static std::vector<std::wstring> PathsOf(IShellItemArray* items)
{
    std::vector<std::wstring> paths;
    if (!items) return paths;
    DWORD count = 0;
    if (FAILED(items->GetCount(&count))) return paths;
    for (DWORD i = 0; i < count; i++)
    {
        IShellItem* item = nullptr;
        if (FAILED(items->GetItemAt(i, &item))) continue;
        PWSTR path = nullptr;
        if (SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH, &path)) && path)
        {
            paths.push_back(path);
            CoTaskMemFree(path);
        }
        item->Release();
    }
    return paths;
}

// Whether a file starts like text XML ('<' after an optional byte-order mark and spaces), i.e. isn't encrypted.
// Same test as Nautilus (Shell\ShellJobs.cs, IsPlainXml). head gets the first 4 KB.
static bool LooksPlain(const std::wstring& path, std::string& head)
{
    head.clear();
    HANDLE h = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) return false;
    char buf[4096];
    DWORD n = 0;
    if (!ReadFile(h, buf, sizeof(buf), &n, nullptr)) n = 0;
    CloseHandle(h);
    const unsigned char* b = reinterpret_cast<const unsigned char*>(buf);
    if (n >= 2 && ((b[0] == 0xFF && b[1] == 0xFE) || (b[0] == 0xFE && b[1] == 0xFF)))
    {
        for (DWORD i = 2; i + 1 < n; i += 2) head.push_back(b[0] == 0xFF ? buf[i] : buf[i + 1]);   // UTF-16 text: keep the ASCII part
        return true;
    }
    head.assign(buf, n);
    DWORD i = (n >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) ? 3 : 0;
    while (i < n && (buf[i] == ' ' || buf[i] == '\t' || buf[i] == '\r' || buf[i] == '\n')) i++;
    return i < n && buf[i] == '<';
}

static bool ContainsNoCase(const std::string& text, const std::string& needle)
{
    if (needle.empty()) return true;
    auto it = std::search(text.begin(), text.end(), needle.begin(), needle.end(),
        [](char a, char b) { return tolower((unsigned char)a) == tolower((unsigned char)b); });
    return it != text.end();
}

// An entry's NautilusShow condition for one selected item.
static bool ShowFor(const std::wstring& condition, const std::wstring& path)
{
    if (condition.empty()) return true;
    DWORD attr = GetFileAttributesW(path.c_str());
    if (attr == INVALID_FILE_ATTRIBUTES || (attr & FILE_ATTRIBUTE_DIRECTORY)) return true;
    std::string head;
    bool plain = LooksPlain(path, head);
    if (_wcsicmp(condition.c_str(), L"encrypted") == 0) return !plain;
    if (_wcsnicmp(condition.c_str(), L"plain", 5) == 0)
    {
        if (!plain) return false;
        size_t colon = condition.find(L':');
        if (colon == std::wstring::npos) return true;
        std::string needle;
        for (wchar_t c : condition.substr(colon + 1)) needle.push_back((char)c);   // ASCII
        return ContainsNoCase(head, needle);
    }
    return true;   // a condition this DLL doesn't know: show it
}

// The entries every selected item has (by key), in the first item's order, whose content condition fits every item.
// Empty when any item has none.
static std::vector<Entry> EntriesFor(IShellItemArray* items, std::wstring* icon)
{
    std::vector<Entry> result;
    auto paths = PathsOf(items);
    if (paths.empty()) return result;
    for (size_t i = 0; i < paths.size(); i++)
    {
        std::wstring typeKey;
        if (!TypeKeyFor(paths[i], typeKey)) return std::vector<Entry>();
        auto entries = ReadEntries(typeKey, i == 0 ? icon : nullptr);
        if (i == 0) { result = entries; continue; }
        result.erase(std::remove_if(result.begin(), result.end(), [&](const Entry& r)
        {
            return std::none_of(entries.begin(), entries.end(), [&](const Entry& e) { return _wcsicmp(e.key.c_str(), r.key.c_str()) == 0; });
        }), result.end());
        if (result.empty()) break;
    }
    result.erase(std::remove_if(result.begin(), result.end(), [&](const Entry& r)
    {
        return std::any_of(paths.begin(), paths.end(), [&](const std::wstring& p) { return !ShowFor(r.show, p); });
    }), result.end());
    return result;
}

static void Run(const std::wstring& command, const std::wstring& path)
{
    std::wstring line = command;
    for (const wchar_t* token : { L"%1", L"%L", L"%V" })
    {
        size_t at;
        while ((at = line.find(token)) != std::wstring::npos) line.replace(at, 2, path);
    }
    std::vector<wchar_t> buf(line.begin(), line.end());
    buf.push_back(0);
    STARTUPINFOW si = {};
    si.cb = sizeof(si);
    PROCESS_INFORMATION pi = {};
    AllowSetForegroundWindow(ASFW_ANY);
    if (CreateProcessW(nullptr, buf.data(), nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi))
    {
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
    }
}

// ----------------------------------------------------------------------------------------------- COM objects

template <class Derived, class Interface>
class ComObject : public Interface
{
protected:
    long m_ref = 1;
public:
    ComObject() { InterlockedIncrement(&g_objects); }
    virtual ~ComObject() { InterlockedDecrement(&g_objects); }

    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == __uuidof(Interface))
        {
            *ppv = static_cast<Interface*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    IFACEMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&m_ref); }
    IFACEMETHODIMP_(ULONG) Release() override
    {
        long r = InterlockedDecrement(&m_ref);
        if (r == 0) delete static_cast<Derived*>(this);
        return r;
    }
};

// One entry of the sub-menu.
class SubCommand : public ComObject<SubCommand, IExplorerCommand>
{
    Entry m_entry;
public:
    explicit SubCommand(const Entry& e) : m_entry(e) {}

    IFACEMETHODIMP GetTitle(IShellItemArray*, LPWSTR* name) override { return SHStrDupW(m_entry.title.c_str(), name); }
    IFACEMETHODIMP GetIcon(IShellItemArray*, LPWSTR* icon) override { *icon = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP GetToolTip(IShellItemArray*, LPWSTR* tip) override { *tip = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP GetCanonicalName(GUID* guid) override { *guid = GUID_NULL; return E_NOTIMPL; }
    IFACEMETHODIMP GetState(IShellItemArray* items, BOOL, EXPCMDSTATE* state) override
    {
        *state = ECS_ENABLED;
        if (items)
        {
            auto entries = EntriesFor(items, nullptr);
            bool here = std::any_of(entries.begin(), entries.end(), [&](const Entry& e) { return _wcsicmp(e.key.c_str(), m_entry.key.c_str()) == 0; });
            if (!here) *state = ECS_HIDDEN;
        }
        return S_OK;
    }
    IFACEMETHODIMP Invoke(IShellItemArray* items, IBindCtx*) override
    {
        for (const auto& p : PathsOf(items)) Run(m_entry.command, p);   // like the classic menu: one start per item
        return S_OK;
    }
    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override
    {
        *flags = (EXPCMDFLAGS)(m_entry.flags & (ECF_SEPARATORBEFORE | ECF_SEPARATORAFTER));
        return S_OK;
    }
    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** e) override { *e = nullptr; return E_NOTIMPL; }
};

class CommandList : public ComObject<CommandList, IEnumExplorerCommand>
{
    std::vector<IExplorerCommand*> m_items;
    ULONG m_pos = 0;
public:
    explicit CommandList(const std::vector<Entry>& entries)
    {
        for (const auto& e : entries)
        {
            auto* c = new (std::nothrow) SubCommand(e);
            if (c) m_items.push_back(c);
        }
    }
    CommandList(const std::vector<IExplorerCommand*>& items, ULONG pos) : m_items(items), m_pos(pos)
    {
        for (auto* c : m_items) c->AddRef();
    }
    ~CommandList() override
    {
        for (auto* c : m_items) c->Release();
    }

    IFACEMETHODIMP Next(ULONG count, IExplorerCommand** out, ULONG* fetched) override
    {
        ULONG n = 0;
        while (n < count && m_pos < m_items.size())
        {
            out[n] = m_items[m_pos++];
            out[n]->AddRef();
            n++;
        }
        if (fetched) *fetched = n;
        return n == count ? S_OK : S_FALSE;
    }
    IFACEMETHODIMP Skip(ULONG count) override
    {
        m_pos = (ULONG)std::min<size_t>(m_items.size(), (size_t)m_pos + count);
        return m_pos < m_items.size() ? S_OK : S_FALSE;
    }
    IFACEMETHODIMP Reset() override { m_pos = 0; return S_OK; }
    IFACEMETHODIMP Clone(IEnumExplorerCommand** out) override
    {
        auto* c = new (std::nothrow) CommandList(m_items, m_pos);
        *out = c;
        return c ? S_OK : E_OUTOFMEMORY;
    }
};

// "Nautilus Tools", the entry in the main menu that opens the sub-menu.
class RootCommand : public ComObject<RootCommand, IExplorerCommand>
{
    std::vector<Entry> m_entries;   // for the selection Explorer last asked about (GetState comes before EnumSubCommands)
    std::wstring m_icon;
public:
    IFACEMETHODIMP GetTitle(IShellItemArray*, LPWSTR* name) override { return SHStrDupW(L"Nautilus Tools", name); }
    IFACEMETHODIMP GetIcon(IShellItemArray* items, LPWSTR* icon) override
    {
        std::wstring i = m_icon;
        if (i.empty() && items) EntriesFor(items, &i);
        if (i.empty())
        {
            std::wstring exe = ReadString(HKEY_CURRENT_USER, kConfig, L"ExePath");
            if (!exe.empty()) i = exe + L",0";
        }
        if (i.empty()) { *icon = nullptr; return E_NOTIMPL; }
        return SHStrDupW(i.c_str(), icon);
    }
    IFACEMETHODIMP GetToolTip(IShellItemArray*, LPWSTR* tip) override { *tip = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP GetCanonicalName(GUID* guid) override { *guid = CLSID_NautilusTools; return S_OK; }
    IFACEMETHODIMP GetState(IShellItemArray* items, BOOL, EXPCMDSTATE* state) override
    {
        m_icon.clear();
        m_entries = EntriesFor(items, &m_icon);
        // hidden for files Nautilus has no menu for (and when the menu has been removed)
        *state = m_entries.empty() ? ECS_HIDDEN : ECS_ENABLED;
        return S_OK;
    }
    IFACEMETHODIMP Invoke(IShellItemArray*, IBindCtx*) override { return E_NOTIMPL; }
    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override { *flags = ECF_HASSUBCOMMANDS; return S_OK; }
    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** e) override
    {
        auto* list = new (std::nothrow) CommandList(m_entries);
        *e = list;
        return list ? S_OK : E_OUTOFMEMORY;
    }
};

class Factory : public ComObject<Factory, IClassFactory>
{
public:
    IFACEMETHODIMP CreateInstance(IUnknown* outer, REFIID riid, void** ppv) override
    {
        *ppv = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        auto* root = new (std::nothrow) RootCommand();
        if (!root) return E_OUTOFMEMORY;
        HRESULT hr = root->QueryInterface(riid, ppv);
        root->Release();
        return hr;
    }
    IFACEMETHODIMP LockServer(BOOL lock) override
    {
        if (lock) InterlockedIncrement(&g_locks);
        else InterlockedDecrement(&g_locks);
        return S_OK;
    }
};

extern "C" HRESULT __stdcall DllGetClassObject(REFCLSID clsid, REFIID riid, void** ppv)
{
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    if (clsid != CLSID_NautilusTools) return CLASS_E_CLASSNOTAVAILABLE;
    auto* f = new (std::nothrow) Factory();
    if (!f) return E_OUTOFMEMORY;
    HRESULT hr = f->QueryInterface(riid, ppv);
    f->Release();
    return hr;
}

extern "C" HRESULT __stdcall DllCanUnloadNow()
{
    return (g_objects == 0 && g_locks == 0) ? S_OK : S_FALSE;
}

// ----------------------------------------------------------------------------------------------- building the package

// From Windows' appxpackaging.h (not in every SDK / MinGW): only what is used here.
struct APPX_PACKAGE_SETTINGS_ { BOOL forceZip32; IUri* hashMethod; };

static const CLSID CLSID_AppxFactory_ = { 0x5842a140, 0xff9f, 0x4166, { 0x8f, 0x5c, 0x62, 0xf5, 0xb7, 0xb0, 0xc7, 0x81 } };
static const IID IID_IAppxFactory_ = { 0xbeb94909, 0xe451, 0x438b, { 0xb5, 0xa7, 0xd7, 0x9e, 0x76, 0x7b, 0x75, 0xd8 } };

struct IAppxPackageWriter_ : public IUnknown
{
    virtual HRESULT STDMETHODCALLTYPE AddPayloadFile(LPCWSTR fileName, LPCWSTR contentType, int compressionOption, IStream* inputStream) = 0;
    virtual HRESULT STDMETHODCALLTYPE Close(IStream* manifest) = 0;
};

struct IAppxFactory_ : public IUnknown
{
    virtual HRESULT STDMETHODCALLTYPE CreatePackageWriter(IStream* outputStream, APPX_PACKAGE_SETTINGS_* settings, IAppxPackageWriter_** writer) = 0;
    // CreatePackageReader, CreateManifestReader, CreateBlockMapReader, CreateValidatedBlockMapReader follow (not used)
};

template <class T> static void SafeRelease(T*& p) { if (p) { p->Release(); p = nullptr; } }

// Builds an (unsigned) package from an AppxManifest.xml and one logo (stored as Assets\logo.png). Returns an HRESULT.
extern "C" HRESULT __stdcall NautilusCreatePackage(LPCWSTR manifestPath, LPCWSTR logoPath, LPCWSTR outputPath)
{
    HRESULT init = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    IAppxFactory_* factory = nullptr;
    IAppxPackageWriter_* writer = nullptr;
    IStream* output = nullptr;
    IStream* logo = nullptr;
    IStream* manifest = nullptr;
    IUri* hash = nullptr;

    HRESULT hr = CoCreateInstance(CLSID_AppxFactory_, nullptr, CLSCTX_INPROC_SERVER, IID_IAppxFactory_, (void**)&factory);
    if (SUCCEEDED(hr)) hr = SHCreateStreamOnFileEx(outputPath, STGM_CREATE | STGM_WRITE | STGM_SHARE_EXCLUSIVE, FILE_ATTRIBUTE_NORMAL, TRUE, nullptr, &output);
    if (SUCCEEDED(hr)) hr = CreateUri(L"http://www.w3.org/2001/04/xmlenc#sha256", Uri_CREATE_CANONICALIZE, 0, &hash);
    if (SUCCEEDED(hr))
    {
        APPX_PACKAGE_SETTINGS_ settings = { FALSE, hash };
        hr = factory->CreatePackageWriter(output, &settings, &writer);
    }
    if (SUCCEEDED(hr)) hr = SHCreateStreamOnFileEx(logoPath, STGM_READ | STGM_SHARE_DENY_WRITE, FILE_ATTRIBUTE_NORMAL, FALSE, nullptr, &logo);
    if (SUCCEEDED(hr)) hr = writer->AddPayloadFile(L"Assets\\logo.png", L"image/png", 0 /* APPX_COMPRESSION_OPTION_NONE */, logo);
    if (SUCCEEDED(hr)) hr = SHCreateStreamOnFileEx(manifestPath, STGM_READ | STGM_SHARE_DENY_WRITE, FILE_ATTRIBUTE_NORMAL, FALSE, nullptr, &manifest);
    if (SUCCEEDED(hr)) hr = writer->Close(manifest);

    SafeRelease(manifest);
    SafeRelease(logo);
    SafeRelease(writer);
    SafeRelease(hash);
    SafeRelease(output);
    SafeRelease(factory);
    if (SUCCEEDED(init)) CoUninitialize();
    return hr;
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH) DisableThreadLibraryCalls(module);
    return TRUE;
}
