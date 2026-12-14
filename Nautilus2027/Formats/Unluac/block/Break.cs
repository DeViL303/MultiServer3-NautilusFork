// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class Break : Block {

    public int target;
    public new string comment;   // Java hides Statement.comment here
  
    public Break(LFunction function, int line, int target) : base(function, line, line, 2) {
      this.target = target;
    }

      public override void walk(Walker w) {
      w.visitStatement(this);
    }
  
      public override void addStatement(Statement statement) {
      throw new InvalidOperationException();
    }

      public override bool isContainer() {
      return false;
    }
  
      public override bool isEmpty() {
      return true;
    }
  
      public override bool breakable() {
      return false;
    }
  
      public override bool hasHeader() {
      return false;
    }
  
      public override bool isUnprotected() {
      //Actually, it is unprotected, but not really a block
      return false;
    }

      public override int getLoopback() {
      throw new InvalidOperationException();
    }

      public override void print(Decompiler d, Output @out) {
      @out.print("do break end");
      if(comment != null) @out.print(" -- " + comment);
    }
  
      public override void printTail(Decompiler d, Output @out) {
      @out.print("break");
      if(comment != null) @out.print(" -- " + comment);
    }
  
  }
}
