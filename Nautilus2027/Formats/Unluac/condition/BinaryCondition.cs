// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class BinaryCondition : Condition {
  
    public enum Operator {
      EQ,
      LT,
      LE,
      GT,
      GE
    }
  
    private static string operator_to_string(Operator op, bool inverted, bool transposed) {
      switch(op) {
        case Operator.EQ: return inverted ? "~=" : "==";
        case Operator.LT: return transposed ? ">" : "<";
        case Operator.LE: return transposed ? ">=" : "<=";
        case Operator.GT: return transposed ? "<" : ">";
        case Operator.GE: return transposed ? "<=" : ">=";
      }
      throw new InvalidOperationException();
    }
  
    private Operator op;
    private int line;
    private Condition.Operand left;
    private Condition.Operand right;
    private bool inverted;
  
    public BinaryCondition(Operator op, int line, Condition.Operand left, Condition.Operand right) : this(op, line, left, right, false) {
    }
  
    private BinaryCondition(Operator op, int line, Condition.Operand left, Condition.Operand right, bool inverted) {
      this.op = op;
      this.line = line;
      this.left = left;
      this.right = right;
      this.inverted = inverted;
    }
  
    public Condition inverse() {
      if(op == Operator.EQ) {
        return new BinaryCondition(op, line, left, right, !inverted);
      } else {
        return new NotCondition(this);
      }
    }
  
    public bool invertible() {
      return op == Operator.EQ;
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
      bool transpose = false;
      Expression leftExpression = left.asExpression(r, line);
      Expression rightExpression = right.asExpression(r, line);
      if(op != Operator.EQ || left.type == Condition.OperandType.K) {
        if(left.isRegister(r) && right.isRegister(r)) {
          transpose = left.getUpdated(r, line) > right.getUpdated(r, line);
        } else {
          int rightIndex = rightExpression.getConstantIndex();
          int leftIndex = leftExpression.getConstantIndex();
          if(rightIndex != -1 && leftIndex != -1) {
            if(left.type == Condition.OperandType.K && rightIndex == leftIndex) {
              transpose = true;
            } else {
              transpose = rightIndex < leftIndex;
            }
          }
        }
      }
      string opstring = operator_to_string(op, inverted, transpose);
      Expression rtn = new BinaryExpression(opstring, !transpose ? leftExpression : rightExpression, !transpose ? rightExpression : leftExpression, Expression.PRECEDENCE_COMPARE, Expression.ASSOCIATIVITY_LEFT);
      /*
      if(inverted) {
        rtn = new UnaryExpression("not ", rtn, Expression.PRECEDENCE_UNARY);
      }
      */
      return rtn;
    }
  
    public override string ToString() {
      return left + " " + operator_to_string(op, inverted, false) + " " + right; 
    }
  
  }
}
