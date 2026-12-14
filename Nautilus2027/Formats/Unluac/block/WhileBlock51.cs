// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class WhileBlock51 : WhileBlock {

    private int unprotectedTarget;
  
    public WhileBlock51(LFunction function, Condition cond, int begin, int end, int unprotectedTarget, CloseType closeType, int closeLine) : base(function, cond, begin, end, closeType, closeLine) {
      this.unprotectedTarget = unprotectedTarget;
    }
  
      public override int scopeEnd() {
      return usingClose && closeType == CloseType.CLOSE ? end - 3 : end - 2;
    }
  
      public override bool isUnprotected() {
      return true;
    }
  
      public override int getUnprotectedLine() {
      return end - 1;
    }
  
      public override int getUnprotectedTarget() {
      return unprotectedTarget;
    }
  
      public override bool isSplitable() {
      return cond.isSplitable();
    }
  
      public override Block[] split(int line, CloseType closeType) {
      Condition[] conds = cond.split();
      cond = conds[0];
      return new Block[] {
        new IfThenElseBlock(function, conds[1], begin, line + 1, end - 1, closeType, line - 1),
        new ElseEndBlock(function, line + 1, end - 1, CloseType.NONE, -1),
      };
    }
  
  }
}
