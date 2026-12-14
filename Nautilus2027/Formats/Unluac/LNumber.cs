// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace Nautilus2027.Unluac
{
  public abstract class LNumber : LObject
  {
    public static LNumber makeInteger(int number) {
      return new LIntNumber(number);
    }

    public static LNumber makeDouble(double x) {
      return new LDoubleNumber(x, LNumberType.NumberMode.MODE_FLOAT);
    }

    public abstract override string toPrintString(int flags);

    //TODO: problem solution for this issue
    public abstract double value();

    public abstract bool integralType();

    public abstract long bits();

    public override int GetHashCode() => base.GetHashCode();
  }

  class LFloatNumber : LNumber
  {
    public static readonly int NAN_SHIFT_OFFSET = 52 - 23;

    public readonly float number;
    public readonly LNumberType.NumberMode mode;

    public LFloatNumber(float number, LNumberType.NumberMode mode) {
      this.number = number;
      this.mode = mode;
    }

    public override string toPrintString(int flags) {
      if(mode == LNumberType.NumberMode.MODE_NUMBER && number == (float) JavaUtil.Round(number)) {
        if(BitConverter.SingleToInt32Bits(number) == BitConverter.SingleToInt32Bits(-0.0f)) {
          return "-0";
        } else {
          return JavaUtil.Str(JavaUtil.D2I(number));
        }
      } else {
        if(float.IsInfinity(number)) {
          return number > 0.0 ? "1e9999" : "-1e9999";
        } else if(float.IsNaN(number)) {
          if(PrintFlag.test(flags, PrintFlag.DISASSEMBLER)) {
            int bits = BitConverter.SingleToInt32Bits(number);
            int canonical = JavaUtil.JavaFloatNaNBits;
            if(bits == canonical) {
              return "NaN";
            } else {
              string sign = "+";
              if(bits < 0) {
                bits ^= unchecked((int)0x80000000);
                sign = "-";
              }
              long lbits = bits ^ canonical;
              // shift by difference in number of bits between double-precision and single-precision
              return "NaN" + sign + JavaUtil.ToHex(lbits << NAN_SHIFT_OFFSET);
            }
          } else {
            return "(0/0)";
          }
        } else {
          return JavaUtil.FloatToString(number);
        }
      }
    }

    public override bool Equals(object o) {
      if(o is LFloatNumber) {
        return BitConverter.SingleToInt32Bits(number) == BitConverter.SingleToInt32Bits(((LFloatNumber) o).number);
      } else if(o is LNumber) {
        return value() == ((LNumber) o).value();
      }
      return false;
    }

    public override int GetHashCode() => base.GetHashCode();

    public override double value() {
      return number;
    }

    public override bool integralType() {
      return false;
    }

    public override long bits() {
      return BitConverter.SingleToInt32Bits(number);
    }
  }

  class LDoubleNumber : LNumber
  {
    public readonly double number;
    public readonly LNumberType.NumberMode mode;

    public LDoubleNumber(double number, LNumberType.NumberMode mode) {
      this.number = number;
      this.mode = mode;
    }

    public override string toPrintString(int flags) {
      if(mode == LNumberType.NumberMode.MODE_NUMBER && number == (double) JavaUtil.Round(number)) {
        if(BitConverter.DoubleToInt64Bits(number) == BitConverter.DoubleToInt64Bits(-0.0)) {
          return "-0";
        } else {
          return JavaUtil.Str(JavaUtil.D2L(number));
        }
      } else {
        if(double.IsInfinity(number)) {
          return number > 0.0 ? "1e9999" : "-1e9999";
        } else if(double.IsNaN(number)) {
          if(PrintFlag.test(flags, PrintFlag.DISASSEMBLER)) {
            long bits = BitConverter.DoubleToInt64Bits(number);
            long canonical = JavaUtil.JavaDoubleNaNBits;
            if(bits == canonical) {
              return "NaN";
            } else {
              string sign = "+";
              if(bits < 0) {
                bits ^= unchecked((long)0x8000000000000000L);
                sign = "-";
              }
              return "NaN" + sign + JavaUtil.ToHex(bits ^ canonical);
            }
          } else {
            // There is normally no way for Lua source code to have a NaN literal.
            // This is the convention of %q.
            // (It may not be the same NaN, but that's probably not achievable in a portable way.)
            return "(0/0)";
          }
        } else {
          return JavaUtil.DoubleToString(number);
        }
      }
    }

    public override bool Equals(object o) {
      if(o is LDoubleNumber) {
        return BitConverter.DoubleToInt64Bits(number) == BitConverter.DoubleToInt64Bits(((LDoubleNumber) o).number);
      } else if(o is LNumber) {
        return value() == ((LNumber) o).value();
      }
      return false;
    }

    public override int GetHashCode() => base.GetHashCode();

    public override double value() {
      return number;
    }

    public override bool integralType() {
      return false;
    }

    public override long bits() {
      return BitConverter.DoubleToInt64Bits(number);
    }
  }

  class LIntNumber : LNumber
  {
    public readonly int number;

    public LIntNumber(int number) {
      this.number = number;
    }

    public override string toPrintString(int flags) {
      return JavaUtil.Str(number);
    }

    public override bool Equals(object o) {
      if(o is LIntNumber) {
        return number == ((LIntNumber) o).number;
      } else if(o is LNumber) {
        return value() == ((LNumber) o).value();
      }
      return false;
    }

    public override int GetHashCode() => base.GetHashCode();

    public override double value() {
      return number;
    }

    public override bool integralType() {
      return true;
    }

    public override long bits() {
      return number;
    }
  }

  class LLongNumber : LNumber
  {
    public readonly long number;

    public LLongNumber(long number) {
      this.number = number;
    }

    public override string toPrintString(int flags) {
      return JavaUtil.Str(number);
    }

    public override bool Equals(object o) {
      if(o is LLongNumber) {
        return number == ((LLongNumber) o).number;
      } else if(o is LNumber) {
        return value() == ((LNumber) o).value();
      }
      return false;
    }

    public override int GetHashCode() => base.GetHashCode();

    public override double value() {
      return number;
    }

    public override bool integralType() {
      return true;
    }

    public override long bits() {
      return number;
    }
  }
}
