// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class Label : Statement {

    private string name;
  
    public Label(int line) {
      name = "lbl_" + line;
    }
  
    public override void walk(Walker w) {
      w.visitStatement(this);
    }
  
      public override void print(Decompiler d, Output @out) {
      @out.print("::" + name + "::");
    }

  }
}
