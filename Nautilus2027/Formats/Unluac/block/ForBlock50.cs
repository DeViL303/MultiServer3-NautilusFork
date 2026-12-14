// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class ForBlock50 : ForBlock {
  
    public ForBlock50(LFunction function, int begin, int end, int register, CloseType closeType, int closeLine) : base(function, begin, end, register, closeType, closeLine, false) {
    }
  
      public override void resolve(Registers r) {
      target = r.getTarget(register, begin - 1);
      start = r.getValue(register, begin - 2);
      stop = r.getValue(register + 1, begin - 1);
      step = r.getValue(register + 2, begin - 1);
    }

      public override void handleVariableDeclarations(Registers r) {
      r.setExplicitLoopVariable(register, begin - 1, end - 1);
      r.setInternalLoopVariable(register + 1, begin - 1, end - 1);
      r.setInternalLoopVariable(register + 2, begin - 1, end - 1);
    }
  
  }
}
