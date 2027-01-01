// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public class FunctionCall : Expression {

    private Expression function;
    private Expression[] arguments;
    private bool multiple;
  
    public FunctionCall(Expression function, Expression[] arguments, bool multiple) : base(PRECEDENCE_ATOMIC) {
      this.function = function;
      this.arguments = arguments;
      this.multiple = multiple;
    }

      public override void walk(Walker w) {
      w.visitExpression(this);
      function.walk(w);
      foreach(Expression expression in arguments) { UnluacAbort.Check();
        expression.walk(w);
      }
    }
  
      public override int getConstantIndex() {
      int index = function.getConstantIndex();
      foreach(Expression argument in arguments) { UnluacAbort.Check();
        index = Math.Max(argument.getConstantIndex(), index);
      }
      return index;
    }
  
      public override bool isMultiple() {
      return multiple;
    }
  
      public override void printMultiple(Decompiler d, Output @out) {
      if(!multiple) {
        @out.print("(");
      }
      print(d, @out);
      if(!multiple) {
        @out.print(")");
      }
    }
  
    private bool isMethodCall() {
      return function.isMemberAccess() && arguments.Length > 0 && function.getTable() == arguments[0];
    }
  
      public override bool beginsWithParen() {
      if(isMethodCall()) {
        Expression obj = function.getTable();
        return obj.isUngrouped() || obj.beginsWithParen();
      } else {
        return function.isUngrouped() || function.beginsWithParen();
      }
    }
  
      public override void print(Decompiler d, Output @out) {
      List<Expression> args = new List<Expression>(arguments.Length);
      if(isMethodCall()) {
        Expression obj = function.getTable();
        if(obj.isUngrouped()) {
          @out.print("(");
          obj.print(d, @out);
          @out.print(")");
        } else {
          obj.print(d, @out);
        }
        @out.print(":");
        @out.print(function.getField());
        for(int i = 1; i < arguments.Length; i++) { UnluacAbort.Check();
          args.Add(arguments[i]);
        }
      } else {
        if(function.isUngrouped()) {
          @out.print("(");
          function.print(d, @out);
          @out.print(")");
        } else {
          function.print(d, @out);
        }
        for(int i = 0; i < arguments.Length; i++) { UnluacAbort.Check();
          args.Add(arguments[i]);
        }
      }
      @out.print("(");
      Expression.printSequence(d, @out, args, false, true);
      @out.print(")");
    }
  
  }
}
