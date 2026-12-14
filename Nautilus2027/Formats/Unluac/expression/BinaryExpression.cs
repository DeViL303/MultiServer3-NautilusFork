// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class BinaryExpression : Expression {

    private string op;
    private Expression left;
    private Expression right;
    private int associativity;
  
    public static BinaryExpression replaceRight(BinaryExpression template, Expression replacement) {
      return new BinaryExpression(template.op, template.left, replacement, template.precedence, template.associativity);
    }
  
    public BinaryExpression(string op, Expression left, Expression right, int precedence, int associativity) : base(precedence) {
      this.op = op;
      this.left = left;
      this.right = right;
      this.associativity = associativity;
    }

      public override void walk(Walker w) {
      w.visitExpression(this);
      left.walk(w);
      right.walk(w);
    }
  
      public override bool isUngrouped() {
      // Nautilus: a binary expression always needs parentheses before it can be indexed or called, even when its
      // left side starts with one: ((a or {}).k or {}).x (the original returned !beginsWithParen() and printed
      // the invalid (a or {}).k or {}.x)
      return true;
    }
  
      public override int getConstantIndex() {
      return Math.Max(left.getConstantIndex(), right.getConstantIndex());
    }
  
      public override bool beginsWithParen() {
      return leftGroup() || left.beginsWithParen();
    }
  
      public override void print(Decompiler d, Output @out) {
      bool leftGroup_ = leftGroup();
      bool rightGroup_ = rightGroup();
      if(leftGroup_) @out.print("(");
      left.print(d, @out);
      if(leftGroup_) @out.print(")");
      @out.print(" ");
      @out.print(op);
      @out.print(" ");
      if(rightGroup_) @out.print("(");
      right.print(d, @out);
      if(rightGroup_) @out.print(")");
    }
  
    public virtual string getOp() {
      return op;
    }
  
    private bool leftGroup() {
      return precedence > left.precedence || (precedence == left.precedence && associativity == ASSOCIATIVITY_RIGHT);
    }
  
    private bool rightGroup() {
      return precedence > right.precedence || (precedence == right.precedence && associativity == ASSOCIATIVITY_LEFT);
    }
  
  }
}
