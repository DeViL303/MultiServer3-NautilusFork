// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class ForBlock51 : ForBlock {

    protected bool forvarPostClose;
  
    public ForBlock51(LFunction function, int begin, int end, int register, CloseType closeType, int closeLine, bool forvarPreClose, bool forvarPostClose) : base(function, begin, end, register, closeType, closeLine, forvarPreClose) {
      this.forvarPostClose = forvarPostClose;
    }

      public override void resolve(Registers r) {
      target = r.getTarget(register + 3, begin - 1);
      start = r.getValue(register, begin - 1);
      stop = r.getValue(register + 1, begin - 1);
      step = r.getValue(register + 2, begin - 1);
    }
  
      public override void handleVariableDeclarations(Registers r) {
      int implicitEnd = end - 1;
      if(forvarPostClose) implicitEnd++;
      r.setInternalLoopVariable(register, begin - 2, implicitEnd);
      r.setInternalLoopVariable(register + 1, begin - 2, implicitEnd);
      r.setInternalLoopVariable(register + 2, begin - 2, implicitEnd);
      int explicitEnd = end - 2;
      if(forvarPreClose && r.getVersion().closesemantics.get() == Version.CloseSemantics.DEFAULT) explicitEnd--;
      r.setExplicitLoopVariable(register + 3, begin - 1, explicitEnd);
    }
  
  }
}
