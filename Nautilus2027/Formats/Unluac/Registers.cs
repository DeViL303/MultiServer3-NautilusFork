// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public class Registers {

    public int registers;
    public int length;
  
    private Declaration[][] decls;
    private Function f;
    public bool isNoDebug;
    private Expression[][] values;
    private int[][] updated;
  
    public Registers(int registers, int length, Declaration[] declList, Function f, bool isNoDebug) {
      this.registers = registers;
      this.length = length;
      decls = JavaUtil.NewArray2<Declaration>(registers, length + 1);
      for(int i = 0; i < declList.Length; i++) { UnluacAbort.Check();
        Declaration decl = declList[i];
        int register = 0;
        while(decls[register][decl.begin] != null) { UnluacAbort.Check();
          register++;
        }
        decl.register = register;
        for(int line = decl.begin; line <= decl.end; line++) { UnluacAbort.Check();
          decls[register][line] = decl; 
        }
      }
      values = JavaUtil.NewArray2<Expression>(registers, length + 1);
      Expression nil = ConstantExpression.createNil(0);
      for(int register = 0; register < registers; register++) { UnluacAbort.Check();
        values[register][0] = nil;
      }
      updated = JavaUtil.NewArray2<int>(registers, length + 1);
      startedLines = new bool[length + 1];
      JavaUtil.Fill(startedLines, false);
      this.f = f;
      this.isNoDebug = isNoDebug;
    }
  
    public virtual Function getFunction() {
      return f;
    }
  
    public virtual bool isAssignable(int register, int line) {
      return isLocal(register, line) && (!decls[register][line].forLoop || isNoDebug);
    }
  
    public virtual bool isLocal(int register, int line) {
      if(register < 0) return false;
      return decls[register][line] != null;
    }
  
    public virtual bool isNewLocal(int register, int line) {
      Declaration decl = decls[register][line];
      return decl != null && decl.begin == line && !decl.forLoop && !decl.forLoopExplicit;
    }
  
    public virtual List<Declaration> getNewLocals(int line) {
      return getNewLocals(line, 0);
    }
  
    public virtual List<Declaration> getNewLocals(int line, int first) {
      first = Math.Max(0, first);
      List<Declaration> locals = new List<Declaration>(Math.Max(registers - first, 0));
      for(int register = first; register < registers; register++) { UnluacAbort.Check();
        if(isNewLocal(register, line)) {
          locals.Add(getDeclaration(register, line));
        }
      }
      return locals;
    }
  
    public virtual Declaration getDeclaration(int register, int line) {
      return decls[register][line];
    }
  
    private bool[] startedLines;
  
    public virtual void startLine(int line) {
      //if(startedLines[line]) return;
      startedLines[line] = true;
      for(int register = 0; register < registers; register++) { UnluacAbort.Check();
        values[register][line] = values[register][line - 1];
        updated[register][line] = updated[register][line - 1];
      }
    }
  
    public virtual bool isKConstant(int register) {
      return f.isConstant(register);
    }
  
    public virtual Expression getExpression(int register, int line) {
      if(isLocal(register, line - 1)) {
        return new LocalVariable(getDeclaration(register, line - 1));
      } else {
        return values[register][line - 1];
      }
    }
  
    public virtual Expression getKExpression(int register, int line) {
      if(f.isConstant(register)) {
        return f.getConstantExpression(f.constantIndex(register));
      } else {
        return getExpression(register, line);
      }
    }
  
    public virtual Expression getKExpression54(int register, bool k, int line) {
      if(k) {
        return f.getConstantExpression(register);
      } else {
        return getExpression(register, line);
      }
    }
  
    public virtual Expression getValue(int register, int line) {
      if(isNoDebug) {
        return getExpression(register, line);
      } else {
        return values[register][line - 1];
      }
    }

    public virtual int getUpdated(int register, int line) {
      return updated[register][line];
    }
  
    public virtual void setValue(int register, int line, Expression expression) {
      values[register][line] = expression;
      updated[register][line] = line;
    }
  
    public virtual Target getTarget(int register, int line) {
      if(!isLocal(register, line)) {
        throw new InvalidOperationException("No declaration exists in register " + register + " at line " + line);
      }
      return new VariableTarget(decls[register][line]);
    }
  
    public virtual void setInternalLoopVariable(int register, int begin, int end) {
      Declaration decl = getDeclaration(register, begin);
      if(decl == null) {
        decl = new Declaration("_FOR_", begin, end);
        decl.register = register;
        newDeclaration(decl, register, begin, end);
        if(!isNoDebug) {
          throw new InvalidOperationException("TEMP");
        }
      } else if(isNoDebug) {
        //
      } else {
        if(decl.begin != begin || decl.end != end) {
          Console.Error.WriteLine("given: " + begin + " " + end);
          Console.Error.WriteLine("expected: " + decl.begin + " " + decl.end);
          throw new InvalidOperationException();
        }
      }
      decl.forLoop = true;
    }
  
    public virtual void setExplicitLoopVariable(int register, int begin, int end) {
      Declaration decl = getDeclaration(register, begin);
      if(decl == null) {
        decl = new Declaration("_FORV_" + register + "_", begin, end);
        decl.register = register;
        newDeclaration(decl, register, begin, end);
        if(!isNoDebug) {
          throw new InvalidOperationException("TEMP");
        }
      } else if(isNoDebug) {
      
      } else {
        if(decl.begin != begin || decl.end != end) {
          Console.Error.WriteLine("given: " + begin + " " + end);
          Console.Error.WriteLine("expected: " + decl.begin + " " + decl.end);
          throw new InvalidOperationException();
        }
      }
      decl.forLoopExplicit = true;
    }
  
    private void newDeclaration(Declaration decl, int register, int begin, int end) {
      for(int line = begin; line <= end; line++) { UnluacAbort.Check();
        decls[register][line] = decl;
      }
    }
  
    public virtual Version getVersion() {
      return f.getVersion();
    }
  
  }
}
