// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class ClosureExpression : Expression {

    private LFunction function;
    private int upvalueLine;
  
    public ClosureExpression(LFunction function, int upvalueLine) : base(PRECEDENCE_ATOMIC) {
      this.function = function;
      this.upvalueLine = upvalueLine;
    }

      public override void walk(Walker w) {
      w.visitExpression(this);
    }
  
    public override int getConstantIndex() {
      return -1;
    }
  
      public override bool isClosure() {
      return true;
    }
  
      public override bool isUngrouped() {
      return true;
    }
  
      public override bool isUpvalueOf(int register) {
      /*
      if(function.header.version == 0x51) {
        return false; //TODO:
      }
      */
      for(int i = 0; i < function.upvalues.Length; i++) {
        LUpvalue upvalue = function.upvalues[i];
        if(upvalue.instack && upvalue.idx == register) {
          return true;
        }
      }
      return false;
    }
  
      public override int closureUpvalueLine() {
      return upvalueLine;
    }
  
      public override void print(Decompiler outer, Output @out) {
      Decompiler d = new Decompiler(function, outer.declList, upvalueLine);
      @out.print("function");
      printMain(@out, d, true);
    }
  
      public override void printClosure(Decompiler outer, Output @out, Target name) {
      Decompiler d = new Decompiler(function, outer.declList, upvalueLine);
      @out.print("function ");
      if(function.numParams >= 1 && d.declList[0].name.Equals("self") && name is TableTarget) {
        name.printMethod(outer, @out);
        printMain(@out, d, false);
      } else {
        name.print(outer, @out, false);
        printMain(@out, d, true);
      }
    }
  
    private void printMain(Output @out, Decompiler d, bool includeFirst) {
      @out.print("(");
      int start = includeFirst ? 0 : 1;
      if(function.numParams > start) {
        new VariableTarget(d.declList[start]).print(d, @out, false);
        for(int i = start + 1; i < function.numParams; i++) {
          @out.print(", ");
          new VariableTarget(d.declList[i]).print(d, @out, false);
        }
      }
      if(function.vararg != 0) {
        if(function.numParams > start) {
          @out.print(", ...");
        } else {
          @out.print("...");
        }
      }
      @out.print(")");
      @out.println();
      @out.indent();
      Decompiler.State result = d.decompile();
      d.print(result, @out);
      @out.dedent();
      @out.print("end");
      //@out.println(); //This is an extra space for formatting
    }
  
  }
}
