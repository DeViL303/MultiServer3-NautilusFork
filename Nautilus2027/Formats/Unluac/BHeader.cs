// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public class BHeader
  {
    private static readonly sbyte[] signature = {
      0x1B, 0x4C, 0x75, 0x61,
    };

    public bool debug = false;

    public readonly Configuration config;
    public readonly Version version;
    public readonly LHeader lheader;
    public readonly LHeaderType lheader_type;
    public readonly BIntegerType integer;
    public readonly BIntegerType sizeT;
    public readonly LBooleanType @bool;
    public readonly LNumberType number;
    public readonly LNumberType linteger;
    public readonly LNumberType lfloat;
    public readonly LStringType @string;
    public readonly LConstantType constant;
    public readonly LAbsLineInfoType abslineinfo;
    public readonly LLocalType local;
    public readonly LUpvalueType upvalue;
    public readonly LFunctionType function;
    public readonly CodeExtract extractor;
    public readonly TypeMap typemap;
    public readonly OpcodeMap opmap;

    public readonly LFunction main;

    public BHeader(Version version, LHeader lheader, TypeMap typemap) : this(version, lheader, typemap, null) {
    }

    public BHeader(Version version, LHeader lheader, TypeMap typemap, LFunction main) {
      this.config = null;
      this.version = version;
      this.lheader = lheader;
      this.lheader_type = version.getLHeaderType();
      integer = lheader.integer;
      sizeT = lheader.sizeT;
      @bool = lheader.@bool;
      number = lheader.number;
      linteger = lheader.linteger;
      lfloat = lheader.lfloat;
      @string = lheader.@string;
      constant = lheader.constant;
      abslineinfo = lheader.abslineinfo;
      local = lheader.local;
      upvalue = lheader.upvalue;
      function = lheader.function;
      extractor = lheader.extractor;
      this.typemap = typemap;
      opmap = version.getOpcodeMap();
      this.main = main;
    }

    public BHeader(ByteBuffer buffer, Configuration config) {
      this.config = config;
      // 4 byte Lua signature
      for(int i = 0; i < signature.Length; i++) { UnluacAbort.Check();
        if(buffer.get() != signature[i]) {
          throw new InvalidOperationException("The input file does not have the signature of a valid Lua file.");
        }
      }

      int versionNumber = 0xFF & buffer.get();
      int major = versionNumber >> 4;
      int minor = versionNumber & 0x0F;

      version = Version.getVersion(config, major, minor);
      if(version == null) {
        throw new InvalidOperationException("The input chunk's Lua version is " + major + "." + minor + "; unluac can only handle Lua 5.0 - Lua 5.4.");
      }

      lheader_type = version.getLHeaderType();
      lheader = lheader_type.parse(buffer, this);
      integer = lheader.integer;
      sizeT = lheader.sizeT;
      @bool = lheader.@bool;
      number = lheader.number;
      linteger = lheader.linteger;
      lfloat = lheader.lfloat;
      @string = lheader.@string;
      constant = lheader.constant;
      abslineinfo = lheader.abslineinfo;
      local = lheader.local;
      upvalue = lheader.upvalue;
      function = lheader.function;
      extractor = lheader.extractor;

      if(config.typemap != null) {
        Tokenizer t = new Tokenizer(System.IO.File.ReadAllBytes(config.typemap));
        string tok;
        Dictionary<int, Type> usertypemap = new Dictionary<int, Type>();
        while((tok = t.next()) != null) { UnluacAbort.Check();
          if(tok.Equals(".type")) {
            tok = t.next();
            if(tok == null) throw new Exception("Unexpected end of typemap file.");
            int opcode;
            if(!JavaUtil.TryParseInt(tok, out opcode)) {
              throw new Exception("Excepted number in typemap file, got \"" + tok + "\".");
            }
            tok = t.next();
            if(tok == null) throw new Exception("Unexpected end of typemap file.");
            Type type = Type.get(tok);
            if(type == null) throw new Exception("Unknown type name \"" + tok + "\" in typemap file.");
            usertypemap[opcode] = type;
          } else {
            throw new Exception("Unexpected token \"" + tok + "\" + in typemap file.");
          }
        }
        typemap = new TypeMap(usertypemap);
      } else {
        typemap = version.getTypeMap();
      }

      if(config.opmap != null) {
        Tokenizer t = new Tokenizer(System.IO.File.ReadAllBytes(config.opmap));
        string tok;
        Dictionary<int, Op> useropmap = new Dictionary<int, Op>();
        while((tok = t.next()) != null) { UnluacAbort.Check();
          if(tok.Equals(".op")) {
            tok = t.next();
            if(tok == null) throw new Exception("Unexpected end of opmap file.");
            int opcode;
            if(!JavaUtil.TryParseInt(tok, out opcode)) {
              throw new Exception("Excepted number in opmap file, got \"" + tok + "\".");
            }
            tok = t.next();
            if(tok == null) throw new Exception("Unexpected end of opmap file.");
            Op op = version.getOpcodeMap().get(tok);
            if(op == null) throw new Exception("Unknown op name \"" + tok + "\" in opmap file.");
            useropmap[opcode] = op;
          } else {
            throw new Exception("Unexpected token \"" + tok + "\" + in opmap file.");
          }
        }
        opmap = new OpcodeMap(useropmap);
      } else {
        opmap = version.getOpcodeMap();
      }

      int upvalues = -1;
      if(versionNumber >= 0x53) {
        upvalues = 0xFF & buffer.get();
        if(debug) {
          Console.WriteLine("-- main chunk upvalue count: " + upvalues);
        }
        // TODO: check this value
      }
      main = function.parse(buffer, this);
      if(upvalues >= 0) {
        if(main.numUpvalues != upvalues) {
          throw new InvalidOperationException("The main chunk has the wrong number of upvalues: " + main.numUpvalues + " (" + upvalues + " expected)");
        }
      }
      if(main.numUpvalues >= 1 && versionNumber >= 0x52 && (main.upvalues[0].name == null || main.upvalues[0].name.Length == 0) && config.mode == Configuration.Mode.DECOMPILE) {
        main.upvalues[0].name = "_ENV";
      }
      main.setLevel(1);
    }
  }
}
