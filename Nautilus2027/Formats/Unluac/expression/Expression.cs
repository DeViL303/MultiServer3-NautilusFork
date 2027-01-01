// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public abstract class Expression {

    public const int PRECEDENCE_OR = 1;
    public const int PRECEDENCE_AND = 2;
    public const int PRECEDENCE_COMPARE = 3;
    public const int PRECEDENCE_BOR = 4;
    public const int PRECEDENCE_BXOR = 5;
    public const int PRECEDENCE_BAND = 6;
    public const int PRECEDENCE_SHIFT = 7;
    public const int PRECEDENCE_CONCAT = 8;
    public const int PRECEDENCE_ADD = 9;
    public const int PRECEDENCE_MUL = 10;
    public const int PRECEDENCE_UNARY = 11;
    public const int PRECEDENCE_POW = 12;
    public const int PRECEDENCE_ATOMIC = 13;
  
    public const int ASSOCIATIVITY_NONE = 0;
    public const int ASSOCIATIVITY_LEFT = 1;
    public const int ASSOCIATIVITY_RIGHT = 2;
  
    public sealed class BinaryOperation {
      public static readonly BinaryOperation CONCAT = new BinaryOperation("..", PRECEDENCE_CONCAT, ASSOCIATIVITY_RIGHT);
      public static readonly BinaryOperation ADD = new BinaryOperation("+", PRECEDENCE_ADD, ASSOCIATIVITY_LEFT);
      public static readonly BinaryOperation SUB = new BinaryOperation("-", PRECEDENCE_ADD, ASSOCIATIVITY_LEFT);
      public static readonly BinaryOperation MUL = new BinaryOperation("*", PRECEDENCE_MUL, ASSOCIATIVITY_LEFT);
      public static readonly BinaryOperation DIV = new BinaryOperation("/", PRECEDENCE_MUL, ASSOCIATIVITY_LEFT);
      public static readonly BinaryOperation IDIV = new BinaryOperation("//", PRECEDENCE_MUL, ASSOCIATIVITY_LEFT);
      public static readonly BinaryOperation MOD = new BinaryOperation("%", PRECEDENCE_MUL, ASSOCIATIVITY_LEFT);
      public static readonly BinaryOperation POW = new BinaryOperation("^", PRECEDENCE_POW, ASSOCIATIVITY_RIGHT);
      public static readonly BinaryOperation BAND = new BinaryOperation("&", PRECEDENCE_BAND, ASSOCIATIVITY_LEFT);
      public static readonly BinaryOperation BOR = new BinaryOperation("|", PRECEDENCE_BOR, ASSOCIATIVITY_LEFT);
      public static readonly BinaryOperation BXOR = new BinaryOperation("~", PRECEDENCE_BXOR, ASSOCIATIVITY_LEFT);
      public static readonly BinaryOperation SHL = new BinaryOperation("<<", PRECEDENCE_SHIFT, ASSOCIATIVITY_LEFT);
      public static readonly BinaryOperation SHR = new BinaryOperation(">>", PRECEDENCE_SHIFT, ASSOCIATIVITY_LEFT);
      public static readonly BinaryOperation OR = new BinaryOperation("or", PRECEDENCE_OR, ASSOCIATIVITY_NONE);
      public static readonly BinaryOperation AND = new BinaryOperation("and", PRECEDENCE_AND, ASSOCIATIVITY_NONE);

      public readonly string op;
      public readonly int precedence;
      public readonly int associativity;

      private BinaryOperation(string op, int precedence, int associativity) {
        this.op = op;
        this.precedence = precedence;
        this.associativity = associativity;
      }
    }

    public sealed class UnaryOperation {
      public static readonly UnaryOperation UNM = new UnaryOperation("-");
      public static readonly UnaryOperation NOT = new UnaryOperation("not ");
      public static readonly UnaryOperation LEN = new UnaryOperation("#");
      public static readonly UnaryOperation BNOT = new UnaryOperation("~");

      public readonly string op;

      private UnaryOperation(string op) {
        this.op = op;
      }
    }

    public static BinaryExpression make(BinaryOperation op, Expression left, Expression right) {
      return make(op, left, right, false);
    }
  
    public static BinaryExpression make(BinaryOperation op, Expression left, Expression right, bool flip) {
      if(flip) {
        Expression swap = left;
        left = right;
        right = swap;
      }
      return new BinaryExpression(op.op, left, right, op.precedence, op.associativity);
    }
  
    public static UnaryExpression make(UnaryOperation op, Expression expression) {
      return new UnaryExpression(op.op, expression, PRECEDENCE_UNARY);
    }
  
    /**
     * Prints @out a sequences of expressions with commas, and optionally
     * handling multiple expressions and return value adjustment.
     */
    public static void printSequence(Decompiler d, Output @out, List<Expression> exprs, bool linebreak, bool multiple) {
      int n = exprs.Count;
      int i = 1;
      foreach(Expression expr in exprs) { UnluacAbort.Check();
        bool last = (i == n);
        if(expr.isMultiple()) {
          last = true;
        }
        if(last) {
          if(multiple) {
            expr.printMultiple(d, @out);
          } else {
            expr.print(d, @out);
          }
          break;
        } else {
          expr.print(d, @out);
          @out.print(",");
          if(linebreak) {
            @out.println();
          } else {
            @out.print(" ");
          }
        }
        i++;
      }
    }
  
    public int precedence;
  
    public Expression(int precedence) {
      this.precedence = precedence;
    }
  
    protected static void printUnary(Decompiler d, Output @out, string op, Expression expression) {
      @out.print(op);
      expression.print(d, @out);
    }
  
    protected static void printBinary(Decompiler d, Output @out, string op, Expression left, Expression right) {
      left.print(d, @out);
      @out.print(" ");
      @out.print(op);
      @out.print(" ");
      right.print(d, @out);
    }
  
    public abstract void walk(Walker w);
  
    public abstract void print(Decompiler d, Output @out);
  
    /**
     * Prints the expression in a context where it is surrounded by braces.
     * (Thus if the expression would begin with a brace, it must be enclosed
     * in parentheses to avoid ambiguity.)
     */
    public virtual void printBraced(Decompiler d, Output @out) {
      print(d, @out);
    }
  
    /**
     * Prints the expression in a context that accepts multiple values.
     * (Thus, if an expression that normally could return multiple values
     * doesn't, it should use parens to adjust to 1.)
     */
    public virtual void printMultiple(Decompiler d, Output @out) {
      print(d, @out);
    }
  
    /**
     * Determines the index of the last-declared constant in this expression.
     * If there is no constant in the expression, return -1.
     */
    public abstract int getConstantIndex();
  
    public virtual int getConstantLine() {
      return -1;
    }
  
    public virtual bool beginsWithParen() {
      return false;
    }
  
    public virtual bool isNil() {
      return false;
    }
  
    public virtual bool isClosure() {
      return false;
    }
  
    public virtual bool isConstant() {
      return false;
    }
  
    /**
     * An ungrouped expression is one that needs to be enclosed in parentheses
     * before it can be dereferenced. This doesn't apply to multiply-valued expressions
     * as those will be given parentheses automatically when converted to a single value.
     * e.g.
     *  (a+b).c; ("asdf"):gsub()
     */
    public virtual bool isUngrouped() {
      return false;
    }
  
    // Only supported for closures
    public virtual bool isUpvalueOf(int register) {
      throw new InvalidOperationException();
    }
  
    public virtual bool isBoolean() {
      return false;
    }
  
    public virtual bool isInteger() {
      return false;
    }
  
    public virtual int asInteger() {
      throw new InvalidOperationException();
    }
  
    public virtual bool isString() {
      return false;
    }
  
    public virtual bool isIdentifier() {
      return false;
    }
  
    /**
     * Determines if this can be part of a function name.
     * Is it of the form: {Name . } Name
     */
    public virtual bool isDotChain() {
      return false;
    }
  
    public virtual int closureUpvalueLine() {
      throw new InvalidOperationException();
    }
  
    public virtual void printClosure(Decompiler d, Output @out, Target name) {
      throw new InvalidOperationException();
    }
  
    public virtual string asName() {
      throw new InvalidOperationException();
    }
  
    public virtual bool isTableLiteral() {
      return false;
    }
  
    public virtual bool isNewEntryAllowed() {
      throw new InvalidOperationException();
    }
  
    public virtual void addEntry(TableLiteral.Entry entry) {
      throw new InvalidOperationException();
    }
  
    /**
     * Whether the expression has more than one return stored into registers.
     */
    public virtual bool isMultiple() {
      return false;
    }
  
    public virtual bool isMemberAccess() {
      return false;
    }
  
    public virtual Expression getTable() {
      throw new InvalidOperationException();
    }
  
    public virtual string getField() {
      throw new InvalidOperationException();
    }  
  
    public virtual bool isBrief() {
      return false;
    }
  
    public virtual bool isEnvironmentTable(Decompiler d) {
      return false;
    }
  
  }
}
