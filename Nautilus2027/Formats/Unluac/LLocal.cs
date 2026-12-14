// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class LLocal : BObject
  {
    public readonly LString name;
    public readonly int start;
    public readonly int end;

    /* Used by the decompiler for annotation. */
    public bool forLoop = false;

    public LLocal(LString name, BInteger start, BInteger end) {
      this.name = name;
      this.start = start.asInt();
      this.end = end.asInt();
    }

    public override string ToString() {
      return name.deref();
    }
  }
}
