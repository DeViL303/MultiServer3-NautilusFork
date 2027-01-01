// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public abstract class LFunctionType : BObjectType<LFunction> {
  
    public static LFunctionType get(Version.FunctionType type) {
      switch(type) {
        case Version.FunctionType.LUA50: return new LFunctionType50();
        case Version.FunctionType.LUA51: return new LFunctionType51();
        case Version.FunctionType.LUA52: return new LFunctionType52();
        case Version.FunctionType.LUA53: return new LFunctionType53();
        case Version.FunctionType.LUA54: return new LFunctionType54();
        default: throw new InvalidOperationException();
      }
    }
  
    protected class LFunctionParseState {
    
      public LString name;
      public int lineBegin;
      public int lineEnd;
      public int lenUpvalues;
      public int lenParameter;
      public int vararg;
      public int maximumStackSize;
      public int length;
      public int[] code;
      public BList<LObject> constants;
      public BList<LFunction> functions;
      public BList<BInteger> lines;
      public BList<LAbsLineInfo> abslineinfo;
      public BList<LLocal> locals;
      public LUpvalue[] upvalues;
    }
  
    public override LFunction parse(ByteBuffer buffer, BHeader header) {
      if(header.debug) {
        Console.WriteLine("-- beginning to parse function");
      }
      if(header.debug) {
        Console.WriteLine("-- parsing name...start...end...upvalues...params...varargs...stack");
      }
      LFunctionParseState s = new LFunctionParseState();
      parse_main(buffer, header, s);
      int[] lines = new int[s.lines.length.asInt()];
      for(int i = 0; i < lines.Length; i++) { UnluacAbort.Check();
        lines[i] = s.lines.get(i).asInt();
      }
      LAbsLineInfo[] abslineinfo = null;
      if(s.abslineinfo != null) {
        abslineinfo = s.abslineinfo.asArray(new LAbsLineInfo[s.abslineinfo.length.asInt()]);
      }
      LFunction lfunc = new LFunction(header, s.name, s.lineBegin, s.lineEnd, s.code, lines, abslineinfo, s.locals.asArray(new LLocal[Math.Max(0, s.locals.length.asInt())]), s.constants.asArray(new LObject[Math.Max(0, s.constants.length.asInt())]), s.upvalues, s.functions.asArray(new LFunction[Math.Max(0, s.functions.length.asInt())]), s.maximumStackSize, s.lenUpvalues, s.lenParameter, s.vararg);
      foreach(LFunction child in lfunc.functions) { UnluacAbort.Check();
        child.parent = lfunc;
      }
      if(s.lines.length.asInt() == 0 && s.locals.length.asInt() == 0) {
        lfunc.stripped = true;
      }
      return lfunc;
    }
  
    public abstract List<Directive> get_directives();
  
    protected abstract void parse_main(ByteBuffer buffer, BHeader header, LFunctionParseState s);
  
    protected void parse_code(ByteBuffer buffer, BHeader header, LFunctionParseState s) {
      if(header.debug) {
        Console.WriteLine("-- beginning to parse bytecode list");
      }
      s.length = header.integer.parse(buffer, header).asInt();
      s.code = new int[s.length];
      for(int i = 0; i < s.length; i++) { UnluacAbort.Check();
        s.code[i] = buffer.getInt();
        if(header.debug) {
          int codepoint = s.code[i];
          CodeExtract ex = header.extractor;
          Op op = header.opmap.get(ex.op.extract(codepoint));
          Console.WriteLine("-- parsed codepoint " + JavaUtil.ToHex(codepoint));
          if(op != null) {
            Console.WriteLine("-- " + op.codePointToString(0, null, codepoint, ex, null, false));
          } else {
            Console.WriteLine("-- " + Op.defaultToString(0, null, codepoint, header.version, ex, false));
          }
        }
      }
    }
  
  
    protected void parse_constants(ByteBuffer buffer, BHeader header, LFunctionParseState s) {
      if(header.debug) {
        Console.WriteLine("-- beginning to parse constants list");
      }
      s.constants = header.constant.parseList(buffer, header);
      if(header.debug) {
        Console.WriteLine("-- beginning to parse functions list");
      }
      s.functions = header.function.parseList(buffer, header);
    }
  
  
    protected void create_upvalues(ByteBuffer buffer, BHeader header, LFunctionParseState s) {
      s.upvalues = new LUpvalue[s.lenUpvalues];
      for(int i = 0; i < s.lenUpvalues; i++) { UnluacAbort.Check();
        s.upvalues[i] = new LUpvalue();
      }
    }
  
    protected void parse_upvalues(ByteBuffer buffer, BHeader header, LFunctionParseState s) {
      BList<LUpvalue> upvalues = header.upvalue.parseList(buffer, header);
      s.lenUpvalues = upvalues.length.asInt();
      s.upvalues = upvalues.asArray(new LUpvalue[s.lenUpvalues]);
    }
  
  
    protected virtual void parse_debug(ByteBuffer buffer, BHeader header, LFunctionParseState s) {
      if(header.debug) {
        Console.WriteLine("-- beginning to parse source lines list");
      }
      s.lines = header.integer.parseList(buffer, header);
      if(header.debug) {
        Console.WriteLine("-- beginning to parse locals list");
      }
      s.locals = header.local.parseList(buffer, header, header.version.locallengthmode.get());
      parse_upvalue_names(buffer, header, s);
    }
  
    protected void parse_upvalue_names(ByteBuffer buffer, BHeader header, LFunctionParseState s) {
      if(header.debug) {
        Console.WriteLine("-- beginning to parse upvalue names list");
      }
      BList<LString> upvalueNames = header.@string.parseList(buffer, header, header.version.upvaluelengthmode.get(), new BInteger(s.lenUpvalues));
      for(int i = 0; i < Math.Min(s.upvalues.Length, upvalueNames.length.asInt()); i++) { UnluacAbort.Check();
        s.upvalues[i].bname = upvalueNames.get(i);
        s.upvalues[i].name = s.upvalues[i].bname.deref();
      }
    }
  
  
  }

  class LFunctionType50 : LFunctionType {

    protected override void parse_main(ByteBuffer buffer, BHeader header, LFunctionParseState s) {
      s.name = header.@string.parse(buffer, header);
      s.lineBegin = header.integer.parse(buffer, header).asInt();
      s.lineEnd = 0;
      s.lenUpvalues = 0xFF & buffer.get();
      create_upvalues(buffer, header, s);
      s.lenParameter = 0xFF & buffer.get();
      s.vararg = 0xFF & buffer.get();
      s.maximumStackSize = 0xFF & buffer.get();
      parse_debug(buffer, header, s);
      parse_constants(buffer, header, s);
      parse_code(buffer, header, s);
    }
  
    public override List<Directive> get_directives() {
      return new List<Directive>(new Directive[] {
        Directive.SOURCE,
        Directive.LINEDEFINED,
        Directive.NUMPARAMS,
        Directive.IS_VARARG,
        Directive.MAXSTACKSIZE,
      });
    }
  
  
  }

  class LFunctionType51 : LFunctionType {
  
    protected override void parse_main(ByteBuffer buffer, BHeader header, LFunctionParseState s) {
      s.name = header.@string.parse(buffer, header);
      s.lineBegin = header.integer.parse(buffer, header).asInt();
      s.lineEnd = header.integer.parse(buffer, header).asInt();
      s.lenUpvalues = 0xFF & buffer.get();
      create_upvalues(buffer, header, s);
      s.lenParameter = 0xFF & buffer.get();
      s.vararg = 0xFF & buffer.get();
      s.maximumStackSize = 0xFF & buffer.get();
      parse_code(buffer, header, s);
      parse_constants(buffer, header, s);
      parse_debug(buffer, header, s);
    }
  
    public override List<Directive> get_directives() {
      return new List<Directive>(new Directive[] {
        Directive.SOURCE,
        Directive.LINEDEFINED,
        Directive.LASTLINEDEFINED,
        Directive.NUMPARAMS,
        Directive.IS_VARARG,
        Directive.MAXSTACKSIZE,
      });
    }
  
  
  }

  class LFunctionType52 : LFunctionType {
  
    protected override void parse_main(ByteBuffer buffer, BHeader header, LFunctionParseState s) {
      s.lineBegin = header.integer.parse(buffer, header).asInt();
      s.lineEnd = header.integer.parse(buffer, header).asInt();
      s.lenParameter = 0xFF & buffer.get();
      s.vararg = 0xFF & buffer.get();
      s.maximumStackSize = 0xFF & buffer.get();
      parse_code(buffer, header, s);
      parse_constants(buffer, header, s);
      parse_upvalues(buffer, header, s);
      s.name = header.@string.parse(buffer, header);
      parse_debug(buffer, header, s);
    }
  
    public override List<Directive> get_directives() {
      return new List<Directive>(new Directive[] {
        Directive.LINEDEFINED,
        Directive.LASTLINEDEFINED,
        Directive.NUMPARAMS,
        Directive.IS_VARARG,
        Directive.MAXSTACKSIZE,
        Directive.SOURCE,
      });
    }
  
  
  }

  class LFunctionType53 : LFunctionType {
  
    protected override void parse_main(ByteBuffer buffer, BHeader header, LFunctionParseState s) {
      s.name = header.@string.parse(buffer, header); //TODO: psource
      s.lineBegin = header.integer.parse(buffer, header).asInt();
      s.lineEnd = header.integer.parse(buffer, header).asInt();
      s.lenParameter = 0xFF & buffer.get();
      s.vararg = 0xFF & buffer.get();
      s.maximumStackSize = 0xFF & buffer.get();
      parse_code(buffer, header, s);
      s.constants = header.constant.parseList(buffer, header);
      parse_upvalues(buffer, header, s);
      s.functions = header.function.parseList(buffer, header);
      parse_debug(buffer, header, s);
    }
  
    public override List<Directive> get_directives() {
      return new List<Directive>(new Directive[] {
        Directive.SOURCE,
        Directive.LINEDEFINED,
        Directive.LASTLINEDEFINED,
        Directive.NUMPARAMS,
        Directive.IS_VARARG,
        Directive.MAXSTACKSIZE,
      });
    }
  
  
  }

  class LFunctionType54 : LFunctionType {
  
    protected override void parse_debug(ByteBuffer buffer, BHeader header, LFunctionParseState s) {
      // TODO: process line info correctly
      s.lines = (new BIntegerType50(false, 1, false)).parseList(buffer, header);
      s.abslineinfo = header.abslineinfo.parseList(buffer, header);
      s.locals = header.local.parseList(buffer, header);
      parse_upvalue_names(buffer, header, s);
    }
  
  
    protected override void parse_main(ByteBuffer buffer, BHeader header, LFunctionParseState s) {
      s.name = header.@string.parse(buffer, header);
      s.lineBegin = header.integer.parse(buffer, header).asInt();
      s.lineEnd = header.integer.parse(buffer, header).asInt();
      s.lenParameter = 0xFF & buffer.get();
      s.vararg = 0xFF & buffer.get();
      s.maximumStackSize = 0xFF & buffer.get();
      parse_code(buffer, header, s);
      s.constants = header.constant.parseList(buffer, header);
      parse_upvalues(buffer, header, s);
      s.functions = header.function.parseList(buffer, header);
      parse_debug(buffer, header, s);
    }
  
    public override List<Directive> get_directives() {
      return new List<Directive>(new Directive[] {
        Directive.SOURCE,
        Directive.LINEDEFINED,
        Directive.LASTLINEDEFINED,
        Directive.NUMPARAMS,
        Directive.IS_VARARG,
        Directive.MAXSTACKSIZE,
      });
    }
  
  
  }
}
