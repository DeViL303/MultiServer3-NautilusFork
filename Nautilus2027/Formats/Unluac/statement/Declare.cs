// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class Declare : Statement {

    private List<Declaration> decls;
  
    public Declare(List<Declaration> decls) {
      this.decls = decls;
    }

      public override void walk(Walker w) {
      w.visitStatement(this);
    }
  
      public override void print(Decompiler d, Output @out) {
      @out.print("local ");
      @out.print(decls[0].name);
      for(int i = 1; i < decls.Count; i++) {
        @out.print(", ");
        @out.print(decls[i].name);
      }
    }
  
  }
}
