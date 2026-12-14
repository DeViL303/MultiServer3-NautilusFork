// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class AlwaysLoop : ContainerBlock {
  
    private bool repeat;
  
    private ConstantExpression condition;
    private Version.WhileFormat whileFormat;
  
    public AlwaysLoop(LFunction function, int begin, int end, CloseType closeType, int closeLine, bool repeat) : base(function, begin, end, closeType, closeLine, 0) {
      this.repeat = repeat;
      this.whileFormat = function.header.version.whileformat.get();
      condition = null;
    }
  
      public override int scopeEnd() {
      return usingClose && closeType == CloseType.CLOSE ? closeLine - 1 : end - 2;
    }
  
      public override bool breakable() {
      return true;
    }
  
      public override bool hasHeader() {
      if(whileFormat == Version.WhileFormat.BOTTOM_CONDITION) {
        return !repeat;
      } else {
        return false;
      }
    }
  
  
  
      public override bool isUnprotected() {
      return true;
    }
  
      public override int getUnprotectedTarget() {
      return begin;
    }
  
      public override int getUnprotectedLine() {
      return end - 1;
    }
  
      public override int getLoopback() {
      return begin;
    }
  
      public override void print(Decompiler d, Output @out) {
      if(repeat) {
        @out.println("repeat");
      } else {
        @out.print("while ");
        if(condition == null) {
          @out.print("true");
        } else {
          condition.print(d, @out);
        }
        @out.println(" do");
      }
      @out.indent();
      Statement.printSequence(d, @out, statements);
      @out.dedent();
      if(repeat) {
        @out.print("until false");
      } else {
        @out.print("end");
      }
    }

      public override bool useConstant(Function f, int index) {
      if(!repeat && condition == null) {
        condition = f.getConstantExpression(index);
        return true;
      } else {
        return false;
      }
    }
  }
}
