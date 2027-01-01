// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public class Return : Statement {

    private Expression[] values;
    public int line = -1;
  
    public Return() {
      values = new Expression[0];
    }
  
    public Return(Expression value) {
      values = new Expression[1];
      values[0] = value;
    }
  
    public Return(Expression[] values) {
      this.values = values;
    }
  
    public override void walk(Walker w) {
      w.visitStatement(this);
      foreach(Expression expression in values) { UnluacAbort.Check();
        expression.walk(w);
      }
    }
  
      public override void print(Decompiler d, Output @out) {
      // Nautilus: "if true then return nil end" as a script's first statement keeps its LOADNIL at pc 0 (the if makes
      // pc 0 a jump target); "do return nil end" would lose it
      if(line == 2 && d.code.length >= 2 && d.code.op(1) == Op.LOADNIL && Environment.GetEnvironmentVariable("UNLUAC_NO_IFTRUERET") != "1") {
        @out.print("if true then ");
        printTail(d, @out);
        @out.print(" end");
        return;
      }
      @out.print("do ");
      printTail(d, @out);
      @out.print(" end");
    }
  
      public override void printTail(Decompiler d, Output @out) {
      @out.print("return");
      if(values.Length > 0) {
        @out.print(" ");
        List<Expression> rtns = new List<Expression>(values.Length);
        foreach(Expression value in values) { UnluacAbort.Check();
          rtns.Add(value);
        }
        Expression.printSequence(d, @out, rtns, false, true);
      }
    }

  }
}
