// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class UnaryExpression : Expression {

    private string op;
    private Expression expression;
  
    public UnaryExpression(string op, Expression expression, int precedence) : base(precedence) {
      this.op = op;
      this.expression = expression;
    }

      public override void walk(Walker w) {
      w.visitExpression(this);
      expression.walk(w);
    }
  
      public override bool isUngrouped() {
      return true;
    }
  
      public override int getConstantIndex() {
      return expression.getConstantIndex();
    }
  
      public override void print(Decompiler d, Output @out) {
      @out.print(op);
      if(precedence > expression.precedence) @out.print("(");
      expression.print(d, @out);
      if(precedence > expression.precedence) @out.print(")");
    }
  
  }
}
