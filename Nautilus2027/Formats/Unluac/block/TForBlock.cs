// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public class TForBlock : ContainerBlock {

    protected int internalRegisterFirst;
    protected int internalRegisterLast;
  
    protected int explicitRegisterFirst;
    protected int explicitRegisterLast;
  
    protected int internalScopeBegin;
    protected int internalScopeEnd;
  
    protected int explicitScopeBegin;
    protected int explicitScopeEnd;
  
    protected int innerScopeEnd;
  
    private Target[] targets;
    private Expression[] values;
  
    public static TForBlock make50(LFunction function, int begin, int end, int register, int length, bool innerClose) {
      int innerScopeEnd = end - 3;
      if(innerClose) {
        innerScopeEnd--;
      }
      return new TForBlock(
        function, begin, end,
        register, register + 1, register + 2, register + 1 + length,
        begin - 1, end - 1,
        begin - 1, end - 1,
        innerScopeEnd
      );
    }
  
    public static TForBlock make51(LFunction function, int begin, int end, int register, int length, bool forvarClose, bool innerClose) {
      int explicitScopeEnd = end - 3;
      int innerScopeEnd = end - 3;
      if(function.header.version.closesemantics.get() == Version.CloseSemantics.JUMP) {
        if(forvarClose) {
          innerScopeEnd--;
        }
      } else {
        if(forvarClose) {
          explicitScopeEnd--;
          innerScopeEnd--;
        }
        if(innerClose) {
          innerScopeEnd--;
        }
      }
      return new TForBlock(
        function, begin, end,
        register, register + 2, register + 3, register + 2 + length,
        begin - 2, end - 1,
        begin - 1, explicitScopeEnd,
        innerScopeEnd
      );
    }
  
    public static TForBlock make54(LFunction function, int begin, int end, int register, int length, bool forvarClose) {
      int innerScopeEnd = end - 3;
      if(forvarClose) {
        innerScopeEnd--;
      }
      return new TForBlock(
        function, begin, end,
        register, register + 3, register + 4, register + 3 + length,
        begin - 2, end,
        begin - 1, end - 3,
        innerScopeEnd
      );
    }
  
    public TForBlock(LFunction function, int begin, int end,
      int internalRegisterFirst, int internalRegisterLast,
      int explicitRegisterFirst, int explicitRegisterLast,
      int internalScopeBegin, int internalScopeEnd,
      int explicitScopeBegin, int explicitScopeEnd,
      int innerScopeEnd
    ) : base(function, begin, end, CloseType.NONE, -1, -1) {
      this.internalRegisterFirst = internalRegisterFirst;
      this.internalRegisterLast = internalRegisterLast;
      this.explicitRegisterFirst = explicitRegisterFirst;
      this.explicitRegisterLast = explicitRegisterLast;
      this.internalScopeBegin = internalScopeBegin;
      this.internalScopeEnd = internalScopeEnd;
      this.explicitScopeBegin = explicitScopeBegin;
      this.explicitScopeEnd = explicitScopeEnd;
      this.innerScopeEnd = innerScopeEnd;
    }

    public virtual List<Target> getTargets(Registers r) {
      List<Target> targets = new List<Target>(explicitRegisterLast - explicitRegisterFirst + 1);
      for(int register = explicitRegisterFirst; register <= explicitRegisterLast; register++) { UnluacAbort.Check();
        targets.Add(r.getTarget(register, begin - 1));
      }
      return targets;
    }
  
    public virtual void handleVariableDeclarations(Registers r) {
      for(int register = internalRegisterFirst; register <= internalRegisterLast; register++) { UnluacAbort.Check();
        r.setInternalLoopVariable(register, internalScopeBegin, internalScopeEnd);
      }
      for(int register = explicitRegisterFirst; register <= explicitRegisterLast; register++) { UnluacAbort.Check();
        r.setExplicitLoopVariable(register, explicitScopeBegin, explicitScopeEnd);
      }
    }
  
      public override void resolve(Registers r) {
      List<Target> targets = getTargets(r);
      List<Expression> values = new List<Expression>(3);
      for(int register = internalRegisterFirst; register <= internalRegisterLast; register++) { UnluacAbort.Check();
        Expression value = r.getValue(register, begin - 1);
        values.Add(value);
        if(value.isMultiple()) break;
      }
    
      this.targets = targets.toArray(new Target[targets.Count]);
      this.values = values.toArray(new Expression[values.Count]);
    }
  
      public override void walk(Walker w) {
      w.visitStatement(this);
      foreach(Expression expression in values) { UnluacAbort.Check();
        expression.walk(w);
      }
      foreach(Statement statement in statements) { UnluacAbort.Check();
        statement.walk(w);
      }
    }
  
      public override int scopeEnd() {
      return innerScopeEnd;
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
      targets[0].print(d, @out, false);
      for(int i = 1; i < targets.Length; i++) { UnluacAbort.Check();
        @out.print(", ");
        targets[i].print(d, @out, false);
      }
      @out.print(" in ");
      values[0].print(d, @out);
      for(int i = 1; i < values.Length; i++) { UnluacAbort.Check();
        @out.print(", ");
        values[i].print(d, @out);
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
