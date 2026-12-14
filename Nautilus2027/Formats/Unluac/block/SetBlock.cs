// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class SetBlock : Block {
  
    public int target;
    private Assignment assign;
    public Condition cond;
    private Registers r;
    private bool finalize = false;
  
    public SetBlock(LFunction function, Condition cond, int target, int line, int begin, int end, Registers r) : base(function, begin, end, 2) {
      if(begin == end) throw new InvalidOperationException();
      this.target = target;
      this.cond = cond;
      this.r = r;
      if(target == -1) {
        throw new InvalidOperationException();
      }
      // Console.WriteLine("-- set block " + begin + " .. " + end);
    }
  
    public override void walk(Walker w) {
      throw new InvalidOperationException();
    }
  
      public override void addStatement(Statement statement) {
      if(!finalize && statement is Assignment) {
        this.assign = (Assignment) statement;
      }/* else if(statement is BooleanIndicator) {
        finalize = true;
      }*/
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
      if(assign != null && assign.getFirstTarget() != null) {
        Assignment assignOut = new Assignment(assign.getFirstTarget(), getValue(), assign.getFirstLine());
        assignOut.print(d, @out);
      } else {
        throw new InvalidOperationException();
      }
    }
  
      public override bool breakable() {
      return false;
    }
  
      public override bool isContainer() {
      return true;
    }
  
      public override bool isEmpty() {
      return true;
    }
  
    public virtual void useAssignment(Assignment assign) {
      this.assign = assign;
      // branch.useExpression(assign.getFirstValue());
    }
  
    public virtual Expression getValue() {
      return cond.asExpression(r);
    }
  
      public override Operation process(Decompiler d) {
      if(ControlFlowHandler.verbose) {
        Console.Write("set expression: ");
        cond.asExpression(r).print(d, new Output());
        Console.WriteLine();
      }
      if(assign != null) {
        assign.replaceValue(target, getValue());
        return new LambdaOperation(end - 1, (r2, block2) => new List<Statement> { assign });
      } else {
        return new LambdaOperation(end - 1, (r2, block2) => {
          if(r2.isLocal(target, end - 1)) {
            return new List<Statement> { new Assignment(r2.getTarget(target, end - 1), cond
                .asExpression(r2), end - 1) };
          }
          r2.setValue(target, end - 1, cond.asExpression(r2));
          return new List<Statement>();
        });
        // return base.process();
      }
    }
  
  }
}
