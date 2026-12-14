// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class Version {

    public static Version getVersion(Configuration config, int major, int minor) {
      return new Version(config, major, minor);
    }
  
    public class Setting<T> {
    
      private T value;
    
      public Setting(T value) {
        this.value = value;
      }
    
      public T get() {
        return value;
      }
    
    }
  
    public enum VarArgType {
      ARG,
      HYBRID,
      ELLIPSIS,
    }
  
    public enum HeaderType {
      LUA50,
      LUA51,
      LUA52,
      LUA53,
      LUA54,
    }
  
    public enum StringType {
      LUA50,
      LUA53,
      LUA54,
    }
  
    public enum UpvalueType {
      LUA50,
      LUA54
    }
  
    public enum FunctionType {
      LUA50,
      LUA51,
      LUA52,
      LUA53,
      LUA54,
    }
  
    public enum TypeMapType {
      LUA50,
      LUA52,
      LUA53,
      LUA54,
    }
  
    public enum OpcodeMapType {
      LUA50,
      LUA51,
      LUA52,
      LUA53,
      LUA54,
    }
  
    public enum UpvalueDeclarationType {
      INLINE,
      HEADER,
    }
  
    public enum InstructionFormat {
      LUA50,
      LUA51,
      LUA54,
    }
  
    public enum WhileFormat {
      TOP_CONDITION,
      BOTTOM_CONDITION,
    }
  
    public enum CloseSemantics {
      DEFAULT,
      JUMP,
      LUA54,
    }
  
    public enum ListLengthMode {
      STRICT, // Negative is illegal
      ALLOW_NEGATIVE, // Negative treated as zero
      IGNORE, // List length is already known; only accept 0 or else ignore
    }
  
    public Setting<VarArgType> varargtype;
    public Setting<bool> useupvaluecountinheader;
    public Setting<InstructionFormat> instructionformat;
    public Setting<int?> outerblockscopeadjustment;
    public Setting<bool> extendedrepeatscope;
    public Setting<bool?> closeinscope;
    public Setting<CloseSemantics> closesemantics;
    public Setting<UpvalueDeclarationType> upvaluedeclarationtype;
    public Setting<Op> fortarget;
    public Setting<Op> tfortarget;
    public Setting<WhileFormat> whileformat;
    public Setting<bool> allowpreceedingsemicolon;
    public Setting<bool> usenestinglongstrings;
    public Setting<string> environmenttable;
    public Setting<bool> useifbreakrewrite;
    public Setting<bool> usegoto;
    public Setting<int?> rkoffset;
    public Setting<bool> allownegativeint;
    public Setting<ListLengthMode> constantslengthmode;
    public Setting<ListLengthMode> functionslengthmode;
    public Setting<ListLengthMode> locallengthmode;
    public Setting<ListLengthMode> upvaluelengthmode;
  
    private readonly int major;
    private readonly int minor;
    private string name;
    private HashSet<string> reservedWords;
    private LHeaderType lheadertype;
    private LStringType lstringtype;
    private LConstantType lconstanttype;
    private LUpvalueType lupvaluetype;
    private LFunctionType lfunctiontype;
    private TypeMap typemap;
    private OpcodeMap opcodemap;
    private Op defaultop;
  
    private Version(Configuration config, int major, int minor) {
      HeaderType headertype;
      StringType stringtype;
      UpvalueType upvaluetype;
      FunctionType functiontype;
      TypeMapType typemap;
      OpcodeMapType opcodemap;
      this.major = major;
      this.minor = minor;
      name = major + "." + minor;
      bool luaj = config.luaj;
      if(major == 5 && minor >= 0 && minor <= 4) {
        switch(minor) {
          case 0:
            varargtype = new(VarArgType.ARG);
            useupvaluecountinheader = new(false);
            headertype = HeaderType.LUA50;
            stringtype = StringType.LUA50;
            upvaluetype = UpvalueType.LUA50;
            functiontype = FunctionType.LUA50;
            typemap = TypeMapType.LUA50;
            opcodemap = OpcodeMapType.LUA50;
            defaultop = Op.DEFAULT;
            instructionformat = new(InstructionFormat.LUA50);
            outerblockscopeadjustment = new(-1);
            extendedrepeatscope = new(true);
            closeinscope = new(true);
            closesemantics = new(CloseSemantics.DEFAULT);
            upvaluedeclarationtype = new(UpvalueDeclarationType.INLINE);
            fortarget = new(Op.FORLOOP);
            tfortarget = new(null);
            whileformat = new(WhileFormat.BOTTOM_CONDITION);
            allowpreceedingsemicolon = new(false);
            usenestinglongstrings = new(true);
            environmenttable = new(null);
            useifbreakrewrite = new(false);
            usegoto = new(false);
            rkoffset = new(250);
            allownegativeint = new(false);
            constantslengthmode = new(ListLengthMode.STRICT);
            functionslengthmode = new(ListLengthMode.STRICT);
            locallengthmode = new(ListLengthMode.STRICT);
            upvaluelengthmode = new(ListLengthMode.STRICT);
            break;
          case 1:
            varargtype = new(VarArgType.HYBRID);
            useupvaluecountinheader = new(false);
            headertype = HeaderType.LUA51;
            stringtype = StringType.LUA50;
            upvaluetype = UpvalueType.LUA50;
            functiontype = FunctionType.LUA51;
            typemap = TypeMapType.LUA50;
            opcodemap = OpcodeMapType.LUA51;
            defaultop = Op.DEFAULT;
            instructionformat = new(InstructionFormat.LUA51);
            outerblockscopeadjustment = new(-1);
            extendedrepeatscope = new(false);
            closeinscope = new(true);
            closesemantics = new(CloseSemantics.DEFAULT);
            upvaluedeclarationtype = new(UpvalueDeclarationType.INLINE);
            fortarget = new(null);
            tfortarget = new(Op.TFORLOOP);
            whileformat = new(WhileFormat.TOP_CONDITION);
            allowpreceedingsemicolon = new(false);
            usenestinglongstrings = new(false);
            environmenttable = new(null);
            useifbreakrewrite = new(false);
            usegoto = new(false);
            rkoffset = new(256);
            allownegativeint = new(luaj);
            constantslengthmode = new(luaj ? ListLengthMode.ALLOW_NEGATIVE : ListLengthMode.STRICT);
            functionslengthmode = new(luaj ? ListLengthMode.ALLOW_NEGATIVE : ListLengthMode.STRICT);
            locallengthmode = new(luaj ? ListLengthMode.ALLOW_NEGATIVE : ListLengthMode.STRICT);
            upvaluelengthmode = new(luaj ? ListLengthMode.ALLOW_NEGATIVE : ListLengthMode.STRICT);
            break;
          case 2:
            varargtype = new(VarArgType.ELLIPSIS);
            useupvaluecountinheader = new(false);
            headertype = HeaderType.LUA52;
            stringtype = StringType.LUA50;
            upvaluetype = UpvalueType.LUA50;
            functiontype = FunctionType.LUA52;
            typemap = TypeMapType.LUA52;
            opcodemap = OpcodeMapType.LUA52;
            defaultop = Op.DEFAULT;
            instructionformat = new(InstructionFormat.LUA51);
            outerblockscopeadjustment = new(0);
            extendedrepeatscope = new(false);
            closeinscope = new(null);
            closesemantics = new(CloseSemantics.JUMP);
            upvaluedeclarationtype = new(UpvalueDeclarationType.HEADER);
            fortarget = new(null);
            tfortarget = new(Op.TFORCALL);
            whileformat = new(WhileFormat.TOP_CONDITION);
            allowpreceedingsemicolon = new(true);
            usenestinglongstrings = new(false);
            environmenttable = new("_ENV");
            useifbreakrewrite = new(true);
            usegoto = new(true);
            rkoffset = new(256);
            allownegativeint = new(luaj);
            constantslengthmode = new(luaj ? ListLengthMode.ALLOW_NEGATIVE : ListLengthMode.STRICT);
            functionslengthmode = new(luaj ? ListLengthMode.ALLOW_NEGATIVE : ListLengthMode.STRICT);
            locallengthmode = new(luaj ? ListLengthMode.ALLOW_NEGATIVE : ListLengthMode.STRICT);
            upvaluelengthmode = new(luaj ? ListLengthMode.ALLOW_NEGATIVE : ListLengthMode.STRICT);
            break;
          case 3:
            varargtype = new(VarArgType.ELLIPSIS);
            useupvaluecountinheader = new(true);
            headertype = HeaderType.LUA53;
            stringtype = StringType.LUA53;
            upvaluetype = UpvalueType.LUA50;
            functiontype = FunctionType.LUA53;
            typemap = TypeMapType.LUA53;
            opcodemap = OpcodeMapType.LUA53;
            defaultop = Op.DEFAULT;
            instructionformat = new(InstructionFormat.LUA51);
            outerblockscopeadjustment = new(0);
            extendedrepeatscope = new(false);
            closeinscope = new(null);
            closesemantics = new(CloseSemantics.JUMP);
            upvaluedeclarationtype = new(UpvalueDeclarationType.HEADER);
            fortarget = new(null);
            tfortarget = new(Op.TFORCALL);
            whileformat = new(WhileFormat.TOP_CONDITION);
            allowpreceedingsemicolon = new(true);
            usenestinglongstrings = new(false);
            environmenttable = new("_ENV");
            useifbreakrewrite = new(true);
            usegoto = new(true);
            rkoffset = new(256);
            allownegativeint = new(true);
            constantslengthmode = new(ListLengthMode.STRICT);
            functionslengthmode = new(ListLengthMode.STRICT);
            locallengthmode = new(ListLengthMode.STRICT);
            upvaluelengthmode = new(ListLengthMode.STRICT);
            break;
          case 4:
            varargtype = new(VarArgType.ELLIPSIS);
            useupvaluecountinheader = new(true);
            headertype = HeaderType.LUA54;
            stringtype = StringType.LUA54;
            upvaluetype = UpvalueType.LUA54;
            functiontype = FunctionType.LUA54;
            typemap = TypeMapType.LUA54;
            opcodemap = OpcodeMapType.LUA54;
            defaultop = Op.DEFAULT54;
            instructionformat = new(InstructionFormat.LUA54);
            outerblockscopeadjustment = new(0);
            extendedrepeatscope = new(false);
            closeinscope = new(false);
            closesemantics = new(CloseSemantics.LUA54);
            upvaluedeclarationtype = new(UpvalueDeclarationType.HEADER);
            fortarget = new(null);
            tfortarget = new(null);
            whileformat = new(WhileFormat.TOP_CONDITION);
            allowpreceedingsemicolon = new(true);
            usenestinglongstrings = new(false);
            environmenttable = new("_ENV");
            useifbreakrewrite = new(true);
            usegoto = new(true);
            rkoffset = new(null);
            allownegativeint = new(true);
            constantslengthmode = new(ListLengthMode.STRICT);
            functionslengthmode = new(ListLengthMode.STRICT);
            locallengthmode = new(ListLengthMode.STRICT);
            upvaluelengthmode = new(ListLengthMode.IGNORE);
            break;
          default: throw new InvalidOperationException();
        }
      } else {
        throw new InvalidOperationException();
      }
    
      reservedWords = new HashSet<string>();
      reservedWords.Add("and");
      reservedWords.Add("break");
      reservedWords.Add("do");
      reservedWords.Add("else");
      reservedWords.Add("elseif");
      reservedWords.Add("end");
      reservedWords.Add("false");
      reservedWords.Add("for");
      reservedWords.Add("function");
      reservedWords.Add("if");
      reservedWords.Add("in");
      reservedWords.Add("local");
      reservedWords.Add("nil");
      reservedWords.Add("not");
      reservedWords.Add("or");
      reservedWords.Add("repeat");
      reservedWords.Add("return");
      reservedWords.Add("then");
      reservedWords.Add("true");
      reservedWords.Add("until");
      reservedWords.Add("while");
      if(usegoto.get()) {
        reservedWords.Add("goto");
      }
    
      this.lheadertype = LHeaderType.get(headertype);
      this.lstringtype = LStringType.get(stringtype);
      this.lconstanttype = new LConstantType();
      this.lupvaluetype = LUpvalueType.get(upvaluetype);
      this.lfunctiontype = LFunctionType.get(functiontype);
      this.typemap = new TypeMap(typemap);
      this.opcodemap = new OpcodeMap(opcodemap);
    }
  
    public int getVersionMajor() {
      return major;
    }
  
    public int getVersionMinor() {
      return minor;
    }
  
    public string getName() {
      return name;
    }
  
    public bool isEnvironmentTable(string name) {
      string env = environmenttable.get();
      if(env != null) {
        return name.Equals(env);
      } else {
        return false;
      }
    }
  
    public bool isReserved(string name) {
      return reservedWords.Contains(name);
    }
  
    public LHeaderType getLHeaderType() {
      return lheadertype;
    }
  
    public LStringType getLStringType() {
      return lstringtype;
    }
  
    public LConstantType getLConstantType() {
      return lconstanttype;
    }
  
    public LUpvalueType getLUpvalueType() {
      return lupvaluetype;
    }
  
    public LFunctionType getLFunctionType() {
      return lfunctiontype;
    }
  
    public TypeMap getTypeMap() {
      return typemap;
    }
  
    public OpcodeMap getOpcodeMap() {
      return opcodemap;
    }
  
    public Op getDefaultOp() {
      return defaultop;
    }
  
  }
}
