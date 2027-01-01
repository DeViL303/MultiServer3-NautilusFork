// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  abstract public class ContainerBlock : Block {

    protected List<Statement> statements;
    protected CloseType closeType;
    protected int closeLine;
    protected bool usingClose;
  
    public ContainerBlock(LFunction function, int begin, int end, CloseType closeType, int closeLine, int priority) : base(function, begin, end, priority) {
      this.closeType = closeType;
      this.closeLine = closeLine;
      this.usingClose = false;
      statements = new List<Statement>(Math.Max(4, end - begin + 1));
    }
  
      public override void walk(Walker w) {
      w.visitStatement(this);
      foreach(Statement statement in statements) { UnluacAbort.Check();
        statement.walk(w);
      }
    }
  
      public override bool isContainer() {
      return begin < end;
    }
  
      public override bool isEmpty() {
      return statements.isEmpty();
    }
  
      public override void addStatement(Statement statement) {
      statements.Add(statement);
    }
  
      public override bool hasCloseLine() {
      return closeType != CloseType.NONE;
    }
  
      public override int getCloseLine() {
      if(closeType == CloseType.NONE) {
        throw new InvalidOperationException();
      }
      return closeLine;
    }
  
      public override void useClose() {
      usingClose = true;
    }
  
  }
}
