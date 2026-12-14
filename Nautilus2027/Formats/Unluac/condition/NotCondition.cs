// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class NotCondition : Condition {
  
    private Condition cond;

    // Nautilus: read by IfThenEndBlock to rebuild a value chain
    public Condition Inner => cond;
  
    public NotCondition(Condition cond) {
      this.cond = cond;
    }

    public Condition inverse() {
      return cond;
    }

    public bool invertible() {
      return true;
    }
  
    public int register() {
      return cond.register();
    }
  
    public bool isRegisterTest() {
      return cond.isRegisterTest();
    }
  
    public bool isOrCondition() {
      return false;
    }
  
    public bool isSplitable() {
      return false;
    }
  
    public Condition[] split() {
      throw new InvalidOperationException();
    }
  
    public Expression asExpression(Registers r) {
      return new UnaryExpression("not ", cond.asExpression(r), Expression.PRECEDENCE_UNARY);
    }
  
    public override string ToString() {
      return "not (" + cond + ")";
    }
  
  }
}
