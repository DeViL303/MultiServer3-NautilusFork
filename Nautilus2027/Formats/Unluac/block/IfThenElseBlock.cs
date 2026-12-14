// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class IfThenElseBlock : ContainerBlock {

    private Condition cond;
    private int elseTarget;
    public ElseEndBlock partner;
  
    private Expression condexpr;
  
    public IfThenElseBlock(LFunction function, Condition cond, int begin, int end, int elseTarget, CloseType closeType, int closeLine) : base(function, begin, end, closeType, closeLine, -1) {
      this.cond = cond;
      this.elseTarget = elseTarget;
    }
  
      public override void resolve(Registers r) {
      condexpr = cond.asExpression(r);
    }
  
      public override void walk(Walker w) {
      w.visitStatement(this);
      condexpr.walk(w);
      foreach(Statement statement in statements) {
        statement.walk(w);
      }
    }
  
      public override bool suppressNewline() {
      return true;
    }
  
      public override int compareTo(Block block) {
      if(block == partner) {
        return -1;
      } else {
        return base.compareTo(block);
      }
    }  
  
      public override bool breakable() {
      return false;
    }
  
      public override int scopeEnd() {
      return usingClose && closeType == CloseType.CLOSE ? closeLine - 1 : end - 2;
    }
  
      public override bool hasHeader() {
      return true;
    }
  
      public override bool isUnprotected() {
      return true;
    }
  
      public override int getUnprotectedLine() {
      return end - 1;
    }
  
      public override int getUnprotectedTarget() {
      return elseTarget;
    }
  
      public override int getLoopback() {
      throw new InvalidOperationException();
    }
  
      public override void print(Decompiler d, Output @out) {
      @out.print("if ");
      condexpr.print(d, @out);
      @out.print(" then");
      @out.println();
      @out.indent();
    
      Statement.printSequence(d, @out, statements);
    
      @out.dedent();
    
      // Handle the "empty else" case
      if(end == elseTarget) {
        @out.println("else");
        @out.println("end");
      }
    
    }
  
  }
}
