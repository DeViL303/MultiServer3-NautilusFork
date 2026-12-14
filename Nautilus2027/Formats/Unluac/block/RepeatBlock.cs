// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class RepeatBlock : ContainerBlock {

    private Condition cond;
    private bool extendedRepeatScope;
    private int _scopeEnd;
  
    private Expression condexpr;
  
    public RepeatBlock(LFunction function, Condition cond, int begin, int end, CloseType closeType, int closeLine, bool extendedRepeatScope, int scopeEnd) : base(function, begin, end, closeType, closeLine, 0) {
      this.cond = cond;
      this.extendedRepeatScope = extendedRepeatScope;
      this._scopeEnd = scopeEnd;
    }
  
      public override void resolve(Registers r) {
      condexpr = cond.asExpression(r);
    }
  
      public override void walk(Walker w) {
      w.visitStatement(this);
      foreach(Statement statement in statements) {
        statement.walk(w);
      }
      condexpr.walk(w);
    }
  
      public override int scopeEnd() {
      if(extendedRepeatScope) {
        return usingClose && closeType != CloseType.NONE ? closeLine - 1 : _scopeEnd;
      } else {
        return usingClose && closeType != CloseType.NONE ? closeLine : base.scopeEnd();
      }
    }
  
      public override bool breakable() {
      return true;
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
  
      public override void print(Decompiler d, Output @out) {
      @out.print("repeat");
      @out.println();
      @out.indent();
      Statement.printSequence(d, @out, statements);
      @out.dedent();
      @out.print("until ");
      condexpr.print(d, @out);
    }
  
  }
}
