// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class OrCondition : Condition {
  
    private Condition left;
    private Condition right;

    // Nautilus: read by IfThenEndBlock to rebuild a value chain
    public Condition Left => left;
    public Condition Right => right;
  
    public OrCondition(Condition left, Condition right) {
      this.left = left;
      this.right = right;
    }

    public Condition inverse() {
      if(invertible()) {
        return new AndCondition(left.inverse(), right.inverse());
      } else {
        return new NotCondition(this);
      }
    }

    public bool invertible() {
      return right.invertible();
    }
  
    public int register() {
      return right.register();
    }
  
    public bool isRegisterTest() {
      return false;
    }
  
    public bool isOrCondition() {
      return true;
    }
  
    public bool isSplitable() {
      return false;
    }
  
    public Condition[] split() {
      throw new InvalidOperationException();
    }
  
    public Expression asExpression(Registers r) {
      return new BinaryExpression("or", left.asExpression(r), right.asExpression(r), Expression.PRECEDENCE_OR, Expression.ASSOCIATIVITY_NONE);
    }
  
    public override string ToString() {
      return "(" + left + " or " + right + ")";
    }
  
  }
}
