// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class BInteger : BObject
  {
    private readonly BigInteger? big;
    private readonly int n;

    private static readonly BigInteger MAX_INT = new BigInteger(int.MaxValue);
    private static readonly BigInteger MIN_INT = new BigInteger(int.MinValue);

    public BInteger(BInteger b) {
      this.big = b.big;
      this.n = b.n;
    }

    public BInteger(int n) {
      this.big = null;
      this.n = n;
    }

    public BInteger(BigInteger big) {
      this.big = big;
      this.n = 0;
    }

    public int asInt() {
      if(big == null) {
        return n;
      } else if(big.Value.CompareTo(MAX_INT) > 0 || big.Value.CompareTo(MIN_INT) < 0) {
        throw new InvalidOperationException("The size of an integer is outside the range that unluac can handle.");
      } else {
        return (int) big.Value;
      }
    }

    public int signum() {
      if(big == null) {
        if(n > 0) return 1;
        if(n < 0) return -1;
        return 0;
      } else {
        return big.Value.Sign;
      }
    }

    public void iterate(Action thunk) {
      if(big == null) {
        int i = n;
        if(i < 0) {
          throw new InvalidOperationException("Illegal negative list length");
        }
        while(i-- != 0) {
          thunk();
        }
      } else {
        BigInteger i = big.Value;
        if(i.Sign < 0) {
          throw new InvalidOperationException("Illegal negative list length");
        }
        while(i.Sign > 0) {
          thunk();
          i = i - BigInteger.One;
        }
      }
    }
  }
}
