// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class ConstantExpression : Expression {

    private Constant constant;
    private bool identifier;
    private int index;
    private int line;
  
    public static ConstantExpression createNil(int line) {
      return new ConstantExpression(new Constant(LNil.NIL), false, -1, line);
    }
  
    public static ConstantExpression createBoolean(bool v) {
      return new ConstantExpression(new Constant(v ? LBoolean.LTRUE : LBoolean.LFALSE), false, -1);
    }
  
    public static ConstantExpression createInteger(int i) {
      return new ConstantExpression(new Constant(i), false, -1);
    }
  
    public static ConstantExpression createDouble(double x) {
      return new ConstantExpression(new Constant(x), false, -1);
    }
  
    private static int getPrecedence(Constant constant) {
      if(constant.isNumber() && constant.isNegative()) {
        return PRECEDENCE_UNARY;
      } else {
        return PRECEDENCE_ATOMIC;
      }
    }
  
    public ConstantExpression(Constant constant, bool identifier, int index) : this(constant, identifier, index, -1) {
    }
  
    private ConstantExpression(Constant constant, bool identifier, int index, int line) : base(getPrecedence(constant)) {
      this.constant = constant;
      this.identifier = identifier;
      this.index = index;
      this.line = line;
    }

      public override void walk(Walker w) {
      w.visitExpression(this);
    }
  
      public override int getConstantIndex() {
      return index;
    }
  
      public override int getConstantLine() {
      return line;
    }
  
      public override void print(Decompiler d, Output @out) {
      constant.print(d, @out, false);
    }
  
      public override void printBraced(Decompiler d, Output @out) {
      constant.print(d, @out, true);
    }
  
      public override bool isConstant() {
      return true;
    }
  
      public override bool isUngrouped() {
      return true;
    }
  
      public override bool isNil() {
      return constant.isNil();
    }
  
      public override bool isBoolean() {
      return constant.isBoolean();
    }
  
      public override bool isInteger() {
      return constant.isInteger();
    }
  
      public override int asInteger() {
      return constant.asInteger();
    }
  
      public override bool isString() {
      return constant.isString();
    }
  
      public override bool isIdentifier() {
      return identifier;
    }
    
      public override string asName() {
      return constant.asName();
    }
  
      public override bool isBrief() {
      return !constant.isString() || constant.asName().Length <= 10;
    }
  
  }
}
