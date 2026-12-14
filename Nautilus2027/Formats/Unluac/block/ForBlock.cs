// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  abstract public class ForBlock : ContainerBlock {

    protected int register;
    protected bool forvarPreClose;
  
    protected Target target;
    protected Expression start;
    protected Expression stop;
    protected Expression step;
  
    public ForBlock(LFunction function, int begin, int end, int register, CloseType closeType, int closeLine, bool forvarPreClose) : base(function, begin, end, closeType, closeLine, -1) {
      this.register = register;
      this.forvarPreClose = forvarPreClose;
    }

    abstract public void handleVariableDeclarations(Registers r);
  
      public override void walk(Walker w) {
      w.visitStatement(this);
      start.walk(w);
      stop.walk(w);
      step.walk(w);
      foreach(Statement statement in statements) {
        statement.walk(w);
      }
    }
  
      public override int scopeEnd() {
      int scopeEnd = end - 2;
      if(forvarPreClose) scopeEnd--;
      if(usingClose && (closeType == CloseType.CLOSE)) scopeEnd--;
      return scopeEnd;
    }
  
      public override bool breakable() {
      return true;
    }
  
      public override bool hasHeader() {
      return true;
    }
  
      public override bool isUnprotected() {
      return false;
    }

      public override int getLoopback() {
      throw new InvalidOperationException();
    }

      public override void print(Decompiler d, Output @out) {
      @out.print("for ");
      target.print(d, @out, false);
      @out.print(" = ");
      start.print(d, @out);
      @out.print(", ");
      stop.print(d, @out);
      if(!step.isInteger() || step.asInteger() != 1) {
        @out.print(", ");
        step.print(d, @out);
      }
      @out.print(" do");
      @out.println();
      @out.indent();
      Statement.printSequence(d, @out, statements);
      @out.dedent();
      @out.print("end");
    }
  
  }
}
