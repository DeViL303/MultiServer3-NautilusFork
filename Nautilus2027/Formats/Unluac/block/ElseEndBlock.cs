// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class ElseEndBlock : ContainerBlock {

    public IfThenElseBlock partner;
  
    public ElseEndBlock(LFunction function, int begin, int end, CloseType closeType, int closeLine) : base(function, begin, end, closeType, closeLine, -1) {
    }
  
      public override int compareTo(Block block) {
      if(block == partner) {
        return 1;
      } else {
        int result = base.compareTo(block);
        return result;
      }
    }  
  
      public override bool breakable() {
      return false;
    }
  
      public override int scopeEnd() {
      return usingClose && closeType == CloseType.CLOSE ? closeLine - 1 : base.scopeEnd();
    }
  
      public override bool hasHeader() {
      return true;
    }
  
      public override bool isUnprotected() {
      return false;
    }
  
      public override int getLoopback() {
      throw new InvalidOperationException();
    }
  
      public override void print(Decompiler d, Output @out) {    
      if(statements.Count == 1 && statements[0] is IfThenEndBlock) {
        @out.print("else");
        statements[0].print(d, @out);
      } else if(statements.Count == 2 && statements[0] is IfThenElseBlock && statements[1] is ElseEndBlock) {
        @out.print("else");
        statements[0].print(d, @out);
        statements[1].print(d, @out);
      } else {
        @out.print("else");
        @out.println();
        @out.indent();
        Statement.printSequence(d, @out, statements);
        @out.dedent();
        @out.print("end");
      }
    }
  
  }
}
