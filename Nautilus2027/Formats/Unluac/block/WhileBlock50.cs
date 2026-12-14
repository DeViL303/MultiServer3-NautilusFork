// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class WhileBlock50 : WhileBlock {

    private int enterTarget;
  
    public WhileBlock50(LFunction function, Condition cond, int begin, int end, int enterTarget, CloseType closeType, int closeLine) : base(function, cond, begin, end, closeType, closeLine) {
      this.enterTarget = enterTarget;
    }
  
      public override int scopeEnd() {
      return usingClose && closeType != CloseType.NONE ? closeLine - 1 : enterTarget - 1;
    }
  
      public override bool isUnprotected() {
      return false;
    }
  
  }
}
