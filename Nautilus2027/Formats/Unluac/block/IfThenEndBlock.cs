// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public class IfThenEndBlock : ContainerBlock {

    private Condition cond;
    private bool redirected;
    private Registers r;
  
    private Expression condexpr;
  
    public IfThenEndBlock(LFunction function, Registers r, Condition cond, int begin, int end) : this(function, r, cond, begin, end, CloseType.NONE, -1, false) {
    }
  
    public IfThenEndBlock(LFunction function, Registers r, Condition cond, int begin, int end, CloseType closeType, int closeLine, bool redirected) : base(function, begin == end ? begin - 1 : begin, end, closeType, closeLine, -1) {
      this.r = r;
      this.cond = cond;
      this.redirected = redirected;
    }
  
      public override int scopeEnd() {
      return usingClose && closeType == CloseType.CLOSE ? closeLine - 1 : base.scopeEnd();
    }
  
      public override void resolve(Registers r) {
      condexpr = cond.asExpression(r);
    }
  
      public override void walk(Walker w) {
      w.visitStatement(this);
      condexpr.walk(w);
      foreach(Statement statement in statements) { UnluacAbort.Check();
        statement.walk(w);
      }
    }
  
      public override bool breakable() {
      return false;
    }
  
      public override bool hasHeader() {
      return false;
    }
  
      public override bool isUnprotected() {
      return false;
    }
  
      public override int getLoopback() {
      throw new InvalidOperationException();
    }
  
      public override Operation process(Decompiler d) {
      int test = cond.register();
      //Console.Error.WriteLine(cond);
      if(!scopeUsed && !redirected && test >= 0 && r.getUpdated(test, end - 1) >= begin && !d.getNoDebug()) {
        // Check for a single assignment
        Assignment assign = null;
        if(statements.Count == 1) {
          Statement stmt = statements[0];
          if(stmt is Assignment) {
            assign = (Assignment)stmt;
            if(assign.getArity() > 1) {
              int line = assign.getFirstLine();
              if(line >= begin && line < end) {
                assign = null;
              }
            }
          }
        }
        bool assignMatches = false;
        if(assign != null) {
          if(assign.hasExcess()) {
            assignMatches = assign.getLastRegister() == test;
          } else {
            assignMatches = assign.getLastTarget().isLocal() && assign.getLastTarget().getIndex() == test;
          }
        }
        if(assign != null && (cond.isRegisterTest() || cond.isOrCondition() || assign.isDeclaration()) && assignMatches || statements.isEmpty()) {
          FinalSetCondition finalset = new FinalSetCondition(end - 1, test);
          finalset.type = FinalSetCondition.Type.VALUE;
          Condition combined;
        
          if(cond.invertible()) {
            combined = new OrCondition(cond.inverse(), finalset);
          } else {
            combined = new AndCondition(cond, finalset);
          }
          // Nautilus: x = a or (b and c) compiles to tests of x that jump past the rest; merged into one condition
          // `not a and b` the original printed (not a and b) and c, but each test leaves its own value in x when it
          // jumps out. Rebuild the chain test by test: `x` then T is x and T, `not x` then T is x or T.
          bool chain = cond is AndCondition && valueChain(cond, finalset, r, test) != null;
          if(chain) {
            Condition fcond = cond;
            FinalSetCondition ffinal = finalset;
            Assignment cassign = assign;
            if(cassign != null) cassign.replaceLastValue(valueChain(fcond, ffinal, r, test));
            return new LambdaOperation(end - 1, (r2, block2) => {
              if(cassign == null) {
                r2.setValue(test, end - 1, valueChain(fcond, ffinal, r2, test));
                return new List<Statement>();
              }
              return new List<Statement> { cassign };
            });
          }
          Assignment fassign;
          if(assign != null) {
            fassign = assign;
            fassign.replaceLastValue(combined.asExpression(r));
          } else {
            fassign = null;
          }
          Condition fcombined = combined;
          return new LambdaOperation(end - 1, (r2, block2) => {
            if(fassign == null) {
              r2.setValue(test, end - 1, fcombined.asExpression(r2));
              return new List<Statement>();
            } else {
              return new List<Statement> { fassign };
            }
          });
        }
      }
      return base.process(d);
    }
  
    private static Expression valueChain(Condition c, Condition then, Registers r, int test) {
      if(c is AndCondition a) {
        if(valueChain(a.Right, then, r, test) == null) return null;
        Condition inner = new ChainCondition(a.Right, then, test);
        return valueChain(a.Left, inner, r, test);
      }
      if(c is OrCondition o && o.Left.register() < 0 && o.Left.invertible()) {
        // (a == k and b) or E: a comparison that jumps on to E when it holds, else the test of b decides
        Condition pc = o.Left;
        if(o.Right is NotCondition on && on.Inner is TestCondition ot && ot.register() == test) {
          var lhs = new BinaryExpression("and", pc.inverse().asExpression(r), ot.asExpression(r), Expression.PRECEDENCE_AND, Expression.ASSOCIATIVITY_NONE);
          return new BinaryExpression("or", lhs, then.asExpression(r), Expression.PRECEDENCE_OR, Expression.ASSOCIATIVITY_NONE);
        }
        if(o.Right is TestCondition ot2 && ot2.register() == test) {
          var lhs = new BinaryExpression("or", pc.asExpression(r), ot2.asExpression(r), Expression.PRECEDENCE_OR, Expression.ASSOCIATIVITY_NONE);
          return new BinaryExpression("and", lhs, then.asExpression(r), Expression.PRECEDENCE_AND, Expression.ASSOCIATIVITY_NONE);
        }
        return null;
      }
      if(c is TestCondition t && t.register() == test)
        return new BinaryExpression("and", t.asExpression(r), then.asExpression(r), Expression.PRECEDENCE_AND, Expression.ASSOCIATIVITY_NONE);
      if(c is NotCondition n && n.Inner is TestCondition nt && nt.register() == test)
        return new BinaryExpression("or", nt.asExpression(r), then.asExpression(r), Expression.PRECEDENCE_OR, Expression.ASSOCIATIVITY_NONE);
      return null;
    }

    // a condition standing for the rest of a value chain, so valueChain can nest without building expressions early
    private sealed class ChainCondition : Condition {
      private readonly Condition c, then;
      private readonly int test;
      public ChainCondition(Condition c, Condition then, int test) { this.c = c; this.then = then; this.test = test; }
      public Expression asExpression(Registers r) => valueChain(c, then, r, test);
      public Condition inverse() => throw new InvalidOperationException();
      public bool invertible() => false;
      public int register() => test;
      public bool isRegisterTest() => false;
      public bool isOrCondition() => false;
      public bool isSplitable() => false;
      public Condition[] split() => throw new InvalidOperationException();
      public override string ToString() => "chain(" + c + ", " + then + ")";
    }

      public override void print(Decompiler d, Output @out) {
      @out.print("if ");
      condexpr.print(d, @out);
      @out.print(" then");
      @out.println();
      @out.indent();
      Statement.printSequence(d, @out, statements);
      @out.dedent();
      @out.print("end");
    }
  
  }
}
