// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class LNumberType : BObjectType<LNumber>
  {
    public enum NumberMode {
      MODE_NUMBER, // Used for Lua 5.0 - 5.2 where numbers can represent integers or floats
      MODE_FLOAT, // Used for floats in Lua 5.3+
      MODE_INTEGER, // Used for integers in Lua 5.3+
    }

    public readonly int size;
    public readonly bool integral;
    public readonly NumberMode mode;

    public LNumberType(int size, bool integral, NumberMode mode) {
      this.size = size;
      this.integral = integral;
      this.mode = mode;
      if(!(size == 4 || size == 8)) {
        throw new InvalidOperationException("The input chunk has an unsupported Lua number size: " + size);
      }
    }

    public double convert(double number) {
      if(integral) {
        switch(size) {
          case 4:
            return JavaUtil.D2I(number);
          case 8:
            return JavaUtil.D2L(number);
        }
      } else {
        switch(size) {
          case 4:
            return (float)number;
          case 8:
            return number;
        }
      }
      throw new InvalidOperationException("The input chunk has an unsupported Lua number format");
    }

    public override LNumber parse(ByteBuffer buffer, BHeader header) {
      LNumber value = null;
      if(integral) {
        switch(size) {
          case 4:
            value = new LIntNumber(buffer.getInt());
            break;
          case 8:
            value = new LLongNumber(buffer.getLong());
            break;
        }
      } else {
        switch(size) {
          case 4:
            value = new LFloatNumber(buffer.getFloat(), mode);
            break;
          case 8:
            value = new LDoubleNumber(buffer.getDouble(), mode);
            break;
        }
      }
      if(value == null) {
        throw new InvalidOperationException("The input chunk has an unsupported Lua number format");
      }
      if(header.debug) {
        Console.WriteLine("-- parsed <number> " + value);
      }
      return value;
    }

    public LNumber createNaN(long bits) {
      if(integral) {
        throw new InvalidOperationException();
      } else {
        switch(size) {
          case 4: {
            int fbits = JavaUtil.JavaFloatNaNBits;
            if(bits < 0) {
              bits ^= unchecked((long)0x8000000000000000L);
              fbits ^= unchecked((int)0x80000000);
            }
            fbits |= (int)(bits >> LFloatNumber.NAN_SHIFT_OFFSET);
            return new LFloatNumber(BitConverter.Int32BitsToSingle(fbits), mode);
          }
          case 8:
            return new LDoubleNumber(BitConverter.Int64BitsToDouble(JavaUtil.JavaDoubleNaNBits ^ bits), mode);
          default:
            throw new InvalidOperationException();
        }
      }
    }

    public LNumber create(double x) {
      if(integral) {
        switch(size) {
          case 4:
            return new LIntNumber(JavaUtil.D2I(x));
          case 8:
            return new LLongNumber(JavaUtil.D2L(x));
          default:
            throw new InvalidOperationException();
        }
      } else {
        switch(size) {
          case 4:
            return new LFloatNumber((float) x, mode);
          case 8:
            return new LDoubleNumber(x, mode);
          default:
            throw new InvalidOperationException();
        }
      }
    }

    public LNumber create(BigInteger x) {
      if(integral) {
        switch(size) {
          case 4:
            return new LIntNumber(checked((int) x));
          case 8:
            return new LLongNumber(checked((long) x));
          default:
            throw new InvalidOperationException();
        }
      } else {
        switch(size) {
          case 4:
            return new LFloatNumber((float) x, mode);
          case 8:
            return new LDoubleNumber((double) x, mode);
          default:
            throw new InvalidOperationException();
        }
      }
    }
  }
}
