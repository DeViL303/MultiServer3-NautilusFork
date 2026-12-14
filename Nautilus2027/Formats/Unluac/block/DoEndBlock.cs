// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class DoEndBlock : ContainerBlock {

    public DoEndBlock(LFunction function, int begin, int end) : base(function, begin, end, CloseType.NONE, -1, 1) {
    }

      public override bool breakable() {
      return false;
    }
  
      public override bool hasHeader() {
      return false;
    }
  
      public override bool isUnprotected() {
      return false;
    }
  
    public override bool allowsPreDeclare() {
      return true;
    }
  
      public override int getLoopback() {
      throw new InvalidOperationException();
    }
  
      public override void print(Decompiler d, Output @out) {
      @out.println("do");
      @out.indent();
      Statement.printSequence(d, @out, statements);
      @out.dedent();
      @out.print("end");
    }
  
  }
}
