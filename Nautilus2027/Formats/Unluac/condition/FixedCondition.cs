// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class FixedCondition : Condition {

    public static FixedCondition TRUE = new FixedCondition(ConstantExpression.createBoolean(true));
  
    private Expression expression;

    private FixedCondition(Expression expr) {
      expression = expr;
    }
  
    public Condition inverse() {
      throw new InvalidOperationException();
    }

    public bool invertible() {
      return false;
    }

    public int register() {
      return -1;
    }

    public bool isRegisterTest() {
      return false;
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
      return expression;
    }

  }
}
