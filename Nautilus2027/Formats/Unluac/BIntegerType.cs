// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace Nautilus2027.Unluac
{
  public abstract class BIntegerType : BObjectType<BInteger>
  {
    public static BIntegerType create50Type(bool signed, int intSize, bool allownegative) {
      return new BIntegerType50(signed, intSize, allownegative);
    }

    public static BIntegerType create54() {
      return new BIntegerType54();
    }

    public virtual int getSize() {
      throw new InvalidOperationException();
    }

    public BInteger create(int n) {
      return new BInteger(n);
    }
  }

  class BIntegerType50 : BIntegerType
  {
    public readonly bool signed;
    public readonly int intSize;
    public readonly bool allownegative;

    public BIntegerType50(bool signed, int intSize, bool allownegative) {
      this.signed = signed;
      this.intSize = intSize;
      this.allownegative = allownegative;
    }

    protected BInteger raw_parse(ByteBuffer buffer, BHeader header) {
      BInteger value;
      if(signed && (intSize == 0 || intSize == 1 || intSize == 2 || intSize == 4)) {
        switch(intSize) {
          case 0:
            value = new BInteger(0);
            break;
          case 1:
            value = new BInteger(buffer.get());
            break;
          case 2:
            value = new BInteger(buffer.getShort());
            break;
          case 4:
            value = new BInteger(buffer.getInt());
            break;
          default:
            throw new InvalidOperationException();
        }
      } else {
        byte[] bytes = new byte[intSize];   // big-endian magnitude, as Java's BigInteger(byte[]) takes it
        int start = 0;
        int delta = 1;
        if(buffer.order() == ByteOrder.LITTLE_ENDIAN) {
          start = intSize - 1;
          delta = -1;
        }
        for(int i = start; i >= 0 && i < intSize; i += delta) {
          bytes[i] = unchecked((byte) buffer.get());
        }
        if(signed) {
          value = new BInteger(new BigInteger(bytes, isUnsigned: false, isBigEndian: true));
        } else {
          value = new BInteger(new BigInteger(bytes, isUnsigned: true, isBigEndian: true));
        }
      }
      if(!allownegative && value.signum() < 0) {
        throw new InvalidOperationException("Illegal number");
      }
      return value;
    }

    public override BInteger parse(ByteBuffer buffer, BHeader header) {
      BInteger value = raw_parse(buffer, header);
      if(header.debug){
        Console.WriteLine("-- parsed <integer> " + value.asInt());
      }
      return value;
    }

    public override int getSize() {
      return intSize;
    }
  }

  class BIntegerType54 : BIntegerType
  {
    public BIntegerType54() {
    }

    public override BInteger parse(ByteBuffer buffer, BHeader header) {
      long x = 0;
      sbyte b;
      do {
        b = buffer.get();
        x = (x << 7) | (long)(b & 0x7F);
      } while((b & 0x80) == 0);
      if(int.MinValue <= x && x <= int.MaxValue) {
        return new BInteger((int) x);
      } else {
        return new BInteger(new BigInteger(x));
      }
    }
  }
}
