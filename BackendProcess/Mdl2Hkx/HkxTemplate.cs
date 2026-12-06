// The one-body HKX template exported by the HDK (template/HKX_TEMPLATE.HKX in the handover), embedded in this assembly.
using System;
using System.IO;

namespace Mdl2Hkx
{
    public static class HkxTemplate
    {
        private static byte[]? _bytes;
        private static byte[]? _meshClassTemplateBytes;

        /// <summary>
        /// Real Home 5.0.0-r1 packfile fixture containing hkpMoppBvTreeShape,
        /// hkpMoppCode and hkpSimpleMeshShape class-name/signature records and object layouts.
        /// It is used only as a schema/template source; no fixture geometry is copied to output.
        /// </summary>
        public static byte[] MeshClassTemplateBytes
        {
            get
            {
                if (_meshClassTemplateBytes != null) return _meshClassTemplateBytes;
                using var s = typeof(HkxTemplate).Assembly.GetManifestResourceStream("Mdl2Hkx.HKX_MESH_CLASS_TEMPLATE.HKX")
                              ?? throw new InvalidOperationException("the Home 5 mesh class template resource is missing from Mdl2Hkx.dll");
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                _meshClassTemplateBytes = ms.ToArray();
                return _meshClassTemplateBytes;
            }
        }

        public static byte[] Bytes
        {
            get
            {
                if (_bytes != null) return _bytes;
                using var s = typeof(HkxTemplate).Assembly.GetManifestResourceStream("Mdl2Hkx.HKX_TEMPLATE.HKX")
                              ?? throw new InvalidOperationException("the HKX template resource is missing from Mdl2Hkx.dll");
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                _bytes = ms.ToArray();
                return _bytes;
            }
        }
    }
}
