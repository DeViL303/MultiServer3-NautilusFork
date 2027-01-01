// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public abstract class LHeaderType : BObjectType<LHeader> {

    public static readonly LHeaderType TYPE50 = new LHeaderType50();
    public static readonly LHeaderType TYPE51 = new LHeaderType51();
    public static readonly LHeaderType TYPE52 = new LHeaderType52();
    public static readonly LHeaderType TYPE53 = new LHeaderType53();
    public static readonly LHeaderType TYPE54 = new LHeaderType54();
  
    public static LHeaderType get(Version.HeaderType type) {
      switch(type) {
        case Version.HeaderType.LUA50: return TYPE50;
        case Version.HeaderType.LUA51: return TYPE51;
        case Version.HeaderType.LUA52: return TYPE52;
        case Version.HeaderType.LUA53: return TYPE53;
        case Version.HeaderType.LUA54: return TYPE54;
        default: throw new InvalidOperationException();
      }
    }
  
    private static readonly sbyte[] luacTail = {
      0x19, unchecked((sbyte) 0x93), 0x0D, 0x0A, 0x1A, 0x0A,
    };
  
    protected static readonly int TEST_INTEGER = 0x5678;
  
    protected static readonly double TEST_FLOAT = 370.5;
  
    protected class LHeaderParseState {
      public BIntegerType integer;
      public BIntegerType sizeT;
      public LNumberType number;
      public LNumberType linteger;
      public LNumberType lfloat;
    
      public int format;
      public LHeader.LEndianness endianness;
    
      public int lNumberSize;
      public bool lNumberIntegrality;
    
      public int lIntegerSize;
      public int lFloatSize;
    
      public int sizeOp;
      public int sizeA;
      public int sizeB;
      public int sizeC;
    }
  
    public override LHeader parse(ByteBuffer buffer, BHeader header) {
      Version version = header.version;
      LHeaderParseState s = new LHeaderParseState();
      parse_main(buffer, header, s);
      LBooleanType @bool = new LBooleanType();
      LStringType @string = version.getLStringType();
      LConstantType constant = version.getLConstantType();
      LAbsLineInfoType abslineinfo = new LAbsLineInfoType();
      LLocalType local = new LLocalType();
      LUpvalueType upvalue = version.getLUpvalueType();
      LFunctionType function = version.getLFunctionType();
      CodeExtract extract = new CodeExtract(header.version, s.sizeOp, s.sizeA, s.sizeB, s.sizeC);
      return new LHeader(s.format, s.endianness, s.integer, s.sizeT, @bool, s.number, s.linteger, s.lfloat, @string, constant, abslineinfo, local, upvalue, function, extract);
    }
  
    public abstract List<Directive> get_directives();
  
    protected abstract void parse_main(ByteBuffer buffer, BHeader header, LHeaderParseState s);
  
    protected void parse_format(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      // 1 byte Lua "format"
      int format = 0xFF & buffer.get();
      if(format != 0) {
        throw new InvalidOperationException("The input chunk reports a non-standard lua format: " + format);
      }
      s.format = format;
      if(header.debug) {
        Console.WriteLine("-- format: " + format);
      }
    }
  
  
    protected void parse_endianness(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      // 1 byte endianness
      int endianness = 0xFF & buffer.get();
      switch(endianness) {
        case 0:
          s.endianness = LHeader.LEndianness.BIG;
          buffer.order(ByteOrder.BIG_ENDIAN);
          break;
        case 1:
          s.endianness = LHeader.LEndianness.LITTLE;
          buffer.order(ByteOrder.LITTLE_ENDIAN);
          break;
        default:
          throw new InvalidOperationException("The input chunk reports an invalid endianness: " + endianness);
      }
      if(header.debug) {
        Console.WriteLine("-- endianness: " + endianness + (endianness == 0 ? " (big)" : " (little)"));
      }
    }
  
  
    protected void parse_int_size(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      // 1 byte int size
      int intSize = 0xFF & buffer.get();
      if(header.debug) {
        Console.WriteLine("-- int size: " + intSize);
      }
      s.integer = new BIntegerType50(true, intSize, header.version.allownegativeint.get());
    }
  
  
    protected void parse_size_t_size(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      // 1 byte sizeT size
      int sizeTSize = 0xFF & buffer.get();
      if(header.debug) {
        Console.WriteLine("-- size_t size: " + sizeTSize);
      }
      s.sizeT = new BIntegerType50(false, sizeTSize, false);
    }
  
  
    protected void parse_instruction_size(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      // 1 byte instruction size
      int instructionSize = 0xFF & buffer.get();
      if(header.debug) {
        Console.WriteLine("-- instruction size: " + instructionSize);
      }
      if(instructionSize != 4) {
        throw new InvalidOperationException("The input chunk reports an unsupported instruction size: " + instructionSize + " bytes");
      }
    }
  
  
    protected void parse_number_size(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      int lNumberSize = 0xFF & buffer.get();
      if(header.debug) {
        Console.WriteLine("-- Lua number size: " + lNumberSize);
      }
      s.lNumberSize = lNumberSize;
    }
  
  
    protected void parse_number_integrality(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      int lNumberIntegralityCode = 0xFF & buffer.get();
      if(header.debug) {
        Console.WriteLine("-- Lua number integrality code: " + lNumberIntegralityCode);
      }
      if(lNumberIntegralityCode > 1) {
        throw new InvalidOperationException("The input chunk reports an invalid code for lua number integrality: " + lNumberIntegralityCode);
      }
      s.lNumberIntegrality = (lNumberIntegralityCode == 1);
    }
  
  
    protected void parse_integer_size(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      int lIntegerSize = 0xFF & buffer.get();
      if(header.debug) {
        Console.WriteLine("-- Lua integer size: " + lIntegerSize);
      }
      if(lIntegerSize < 2) {
        throw new InvalidOperationException("The input chunk reports an integer size that is too small: " + lIntegerSize);
      }
      s.lIntegerSize = lIntegerSize;
    }
  
    protected void parse_float_size(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      int lFloatSize = 0xFF & buffer.get();
      if(header.debug) {
        Console.WriteLine("-- Lua float size: " + lFloatSize);
      }
      s.lFloatSize = lFloatSize;
    }
  
    protected void parse_number_format_53(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      sbyte[] endianness = new sbyte[s.lIntegerSize];
      for(int k = 0; k < endianness.Length; k++) endianness[k] = buffer.get();
      sbyte test_high = unchecked((sbyte) ((TEST_INTEGER >> 8) & 0xFF));
      sbyte test_low = unchecked((sbyte) (TEST_INTEGER & 0xFF));
    
      if(endianness[0] == test_low && endianness[1] == test_high) {
        s.endianness = LHeader.LEndianness.LITTLE;
        buffer.order(ByteOrder.LITTLE_ENDIAN);
      } else if(endianness[s.lIntegerSize - 1] == test_low && endianness[s.lIntegerSize - 2] == test_high) {
        s.endianness = LHeader.LEndianness.BIG;
        buffer.order(ByteOrder.BIG_ENDIAN);
      } else {
        throw new InvalidOperationException("The input chunk reports an invalid endianness: " + "[" + string.Join(", ", endianness) + "]");
      }
      s.linteger = new LNumberType(s.lIntegerSize, true, LNumberType.NumberMode.MODE_INTEGER);
      s.lfloat = new LNumberType(s.lFloatSize, false, LNumberType.NumberMode.MODE_FLOAT);
      double floatcheck = s.lfloat.parse(buffer, header).value();
      if(floatcheck != s.lfloat.convert(TEST_FLOAT)) {
        throw new InvalidOperationException("The input chunk is using an unrecognized floating point format: " + floatcheck);
      }
    }
  
    protected void parse_extractor(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      s.sizeOp = 0xFF & buffer.get();
      s.sizeA = 0xFF & buffer.get();
      s.sizeB = 0xFF & buffer.get();
      s.sizeC = 0xFF & buffer.get();
      if(header.debug) {
        Console.WriteLine("-- Lua opcode extractor sizeOp: " + s.sizeOp + ", sizeA: " + s.sizeA + ", sizeB: " + s.sizeB + ", sizeC: " + s.sizeC);
      }
    }
  
  
    protected void parse_tail(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      for(int i = 0; i < luacTail.Length; i++) { UnluacAbort.Check();
        if(buffer.get() != luacTail[i]) {
          throw new InvalidOperationException("The input file does not have the header tail of a valid Lua file (it may be corrupted).");
        }
      }
    }
  
  
  }

  class LHeaderType50 : LHeaderType {
  
    private static readonly double TEST_NUMBER = 3.14159265358979323846E7;
  
    protected override void parse_main(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      s.format = 0;
      parse_endianness(buffer, header, s);
      parse_int_size(buffer, header, s);
      parse_size_t_size(buffer, header, s);
      parse_instruction_size(buffer, header, s);
      parse_extractor(buffer, header, s);
      parse_number_size(buffer, header, s);
      LNumberType lfloat = new LNumberType(s.lNumberSize, false, LNumberType.NumberMode.MODE_NUMBER);
      LNumberType linteger = new LNumberType(s.lNumberSize, true, LNumberType.NumberMode.MODE_NUMBER);
      buffer.mark();
      double floatcheck = lfloat.parse(buffer, header).value();
      buffer.reset();
      double intcheck = linteger.parse(buffer, header).value();
      if(floatcheck == lfloat.convert(TEST_NUMBER)) {
        s.number = lfloat;
      } else if(intcheck == linteger.convert(TEST_NUMBER)) {
        s.number = linteger;
      } else {
        throw new InvalidOperationException("The input chunk is using an unrecognized number format: " + intcheck);
      }
    }
  
    public override List<Directive> get_directives() {
      return new List<Directive>(new Directive[] {
         Directive.ENDIANNESS,
         Directive.INT_SIZE,
         Directive.SIZE_T_SIZE,
         Directive.INSTRUCTION_SIZE,
         Directive.SIZE_OP,
         Directive.SIZE_A,
         Directive.SIZE_B,
         Directive.SIZE_C,
         Directive.NUMBER_FORMAT,
      });
    }
  
  
  }

  class LHeaderType51 : LHeaderType {
  
    protected override void parse_main(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      parse_format(buffer, header, s);
      parse_endianness(buffer, header, s);
      parse_int_size(buffer, header, s);
      parse_size_t_size(buffer, header, s);
      parse_instruction_size(buffer, header, s);
      parse_number_size(buffer, header, s);
      parse_number_integrality(buffer, header, s);
      s.number = new LNumberType(s.lNumberSize, s.lNumberIntegrality, LNumberType.NumberMode.MODE_NUMBER);
    }
  
    public override List<Directive> get_directives() {
      return new List<Directive>(new Directive[] {
         Directive.FORMAT,
         Directive.ENDIANNESS,
         Directive.INT_SIZE,
         Directive.SIZE_T_SIZE,
         Directive.INSTRUCTION_SIZE,
         Directive.NUMBER_FORMAT,
      });
    }
  
  
  }

  class LHeaderType52 : LHeaderType {
  
    protected override void parse_main(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      parse_format(buffer, header, s);
      parse_endianness(buffer, header, s);
      parse_int_size(buffer, header, s);
      parse_size_t_size(buffer, header, s);
      parse_instruction_size(buffer, header, s);
      parse_number_size(buffer, header, s);
      parse_number_integrality(buffer, header, s);
      parse_tail(buffer, header, s);
      s.number = new LNumberType(s.lNumberSize, s.lNumberIntegrality, LNumberType.NumberMode.MODE_NUMBER);
    }
  
    public override List<Directive> get_directives() {
      return new List<Directive>(new Directive[] {
         Directive.FORMAT,
         Directive.ENDIANNESS,
         Directive.INT_SIZE,
         Directive.SIZE_T_SIZE,
         Directive.INSTRUCTION_SIZE,
         Directive.NUMBER_FORMAT,
      });
    }
  
  
  }

  class LHeaderType53 : LHeaderType {
  
    protected override void parse_main(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      parse_format(buffer, header, s);
      parse_tail(buffer, header, s);
      parse_int_size(buffer, header, s);
      parse_size_t_size(buffer, header, s);
      parse_instruction_size(buffer, header, s);
      parse_integer_size(buffer, header, s);
      parse_float_size(buffer, header, s);
      parse_number_format_53(buffer, header, s);
    }
  
    public override List<Directive> get_directives() {
      return new List<Directive>(new Directive[] {
         Directive.FORMAT,
         Directive.INT_SIZE,
         Directive.SIZE_T_SIZE,
         Directive.INSTRUCTION_SIZE,
         Directive.INTEGER_FORMAT,
         Directive.FLOAT_FORMAT,
         Directive.ENDIANNESS,
      });
    }
  
  
  }

  class LHeaderType54 : LHeaderType {
  
    protected override void parse_main(ByteBuffer buffer, BHeader header, LHeaderParseState s) {
      parse_format(buffer, header, s);
      parse_tail(buffer, header, s);
      parse_instruction_size(buffer, header, s);
      parse_integer_size(buffer, header, s);
      parse_float_size(buffer, header, s);
      parse_number_format_53(buffer, header, s);
      s.integer = new BIntegerType54();
      s.sizeT = new BIntegerType54();
    }
  
    public override List<Directive> get_directives() {
      return new List<Directive>(new Directive[] {
          Directive.FORMAT,
          Directive.INSTRUCTION_SIZE,
          Directive.INTEGER_FORMAT,
          Directive.FLOAT_FORMAT,
          Directive.ENDIANNESS,
       });
    }
  
  
  }
}
