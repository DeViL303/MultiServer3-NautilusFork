// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class LAbsLineInfo : LObject
  {
    public readonly int pc;
    public readonly int line;

    public LAbsLineInfo(int pc, int line) {
      this.pc = pc;
      this.line = line;
    }

    public override bool Equals(object o) {
      if(o is LAbsLineInfo) {
        LAbsLineInfo other = (LAbsLineInfo) o;
        return pc == other.pc && line == other.line;
      } else {
        return false;
      }
    }

    public override int GetHashCode() => base.GetHashCode();
  }
}
