// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class Vararg : Expression {

    private bool multiple;
  
    public Vararg(int length, bool multiple) : base(PRECEDENCE_ATOMIC) {
      this.multiple = multiple;
    }

      public override void walk(Walker w) {
      w.visitExpression(this);
    }
  
      public override int getConstantIndex() {
      return -1;
    }
  
      public override void print(Decompiler d, Output @out) {
      //@out.print("...");
      @out.print(multiple ? "..." : "(...)");
    }
  
      public override void printMultiple(Decompiler d, Output @out) {
      @out.print(multiple ? "..." : "(...)");
    }
    
      public override bool isMultiple() {
      return multiple;
    }
  
  }
}
