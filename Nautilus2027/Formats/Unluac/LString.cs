// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class LString : LObject
  {
    public static readonly LString NULL = new LString("");

    public string value;
    public char terminator;
    public bool islong;

    public LString(string value) : this(value, '\0', false) {
    }

    public LString(string value, char terminator) : this(value, terminator, false) {
    }

    public LString(string value, char terminator, bool islong) {
      this.value = value;
      this.terminator = terminator;
      this.islong = islong;
    }

    public override string deref() {
      return value;
    }

    public override string toPrintString(int flags) {
      if(ReferenceEquals(this, NULL)) {
        return "null";
      } else {
        string prefix = "";
        string suffix = "";
        if(islong) prefix = "L";
        if(PrintFlag.test(flags, PrintFlag.SHORT)) {
          int LIMIT = 20;
          if(value.Length > LIMIT) suffix = " (truncated)";
          return prefix + StringUtils.toPrintString(value, LIMIT) + suffix;
        } else {
          return prefix + StringUtils.toPrintString(value);
        }
      }
    }

    public override bool Equals(object o) {
      if(ReferenceEquals(this, NULL) || ReferenceEquals(o, NULL)) {
        return ReferenceEquals(this, o);
      } else if(o is LString) {
        LString os = (LString) o;
        return os.value.Equals(value) && os.islong == islong;
      }
      return false;
    }

    public override int GetHashCode() => base.GetHashCode();
  }
}
