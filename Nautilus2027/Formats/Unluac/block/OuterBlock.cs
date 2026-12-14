// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class OuterBlock : ContainerBlock {

    public OuterBlock(LFunction function, int length) : base(function, 0, length + 1, CloseType.NONE, -1, -2) {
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
  
      public override int getLoopback() {
      throw new InvalidOperationException();
    }
  
      public override int scopeEnd() {
      return (end - 1) + function.header.version.outerblockscopeadjustment.get().Value;
    }
  
      public override void print(Decompiler d, Output @out) {
      /* extra return statement */
      int last = statements.Count - 1;
      if(last < 0 || !(statements[last] is Return)) {
        throw new InvalidOperationException(statements[last].ToString());
      }
      statements.remove(last);
      Statement.printSequence(d, @out, statements);
    }
  
  }
}
