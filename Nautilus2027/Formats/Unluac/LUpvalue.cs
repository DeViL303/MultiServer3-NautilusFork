// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class LUpvalue : BObject
  {
    public bool instack;
    public int idx;

    public string name;
    public LString bname;
    public int kind;

    public override bool Equals(object obj) {
      if(obj is LUpvalue) {
        LUpvalue upvalue = (LUpvalue) obj;
        if(!(instack == upvalue.instack && idx == upvalue.idx && kind == upvalue.kind)) {
          return false;
        }
        if(ReferenceEquals(name, upvalue.name)) {
          return true;
        }
        return name != null && name.Equals(upvalue.name);
      } else {
        return false;
      }
    }

    public override int GetHashCode() => base.GetHashCode();
  }
}
