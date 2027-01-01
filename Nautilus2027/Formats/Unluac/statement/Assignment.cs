// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public class Assignment : Statement {

    private List<Target> targets = new List<Target>(5);
    private List<Expression> values = new List<Expression>(5);
    private List<int> lines = new List<int>(5);
  
    private bool allnil = true;
    private bool _declare = false;
    private int declareStart = 0;
    private int register = -1;
  
    public Assignment() {
    
    }
  
      public override void walk(Walker w) {
      w.visitStatement(this);
      foreach(Target target in targets) { UnluacAbort.Check();
        target.walk(w);
      }
      foreach(Expression expression in values) { UnluacAbort.Check();
        expression.walk(w);
      }
    }
  
      public override bool beginsWithParen() {
      return !_declare && targets[0].beginsWithParen();
    }
  
    public virtual Target getFirstTarget() {
      return targets[0];
    }
  
    public virtual Target getLastTarget() {
      return targets[targets.Count - 1];
    }
  
    public virtual Expression getFirstValue() {
      return values[0];
    }
  
    public virtual void replaceLastValue(Expression value) {
      values[values.Count - 1] = value;
    }
  
    public virtual int getFirstLine() {
      return lines[0];
    }
  
    public virtual bool assignsTarget(Declaration decl) {
      foreach(Target target in targets) { UnluacAbort.Check();
        if(target.isDeclaration(decl)) {
          return true;
        }
      }
      return false;
    }
  
    public virtual int getArity() {
      return targets.Count;
    }
  
    public Assignment(Target target, Expression value, int line) {
      targets.Add(target);
      values.Add(value);
      lines.Add(line);
      allnil = allnil && value.isNil();
    }

    public virtual void addFirst(Target target, Expression value, int line) {
      targets.Add(0, target);
      values.Add(0, value);
      lines.Add(0, line);
      allnil = allnil && value.isNil();
    }
  
    public virtual void addLast(Target target, Expression value, int line) {
      if(targets.Contains(target)) {
        int index0 = targets.IndexOf(target);
        targets.remove(index0);
        value = values.remove(index0);
        lines.remove(index0);
      }
      int index = targets.Count;
      targets.Add(target);
      values.Add(index, value);
      lines.Add(index, line);
      allnil = allnil && value.isNil();
    }
  
    public virtual bool hasExcess() {
      return values.Count > targets.Count;
    }
  
    public virtual void addExcessValue(Expression value, int line, int register) {
      values.Add(value);
      lines.Add(line);
      allnil = false; // Excess can't be implicit
      int firstRegister = register - (values.Count - 1);
      if(this.register != -1 && this.register != firstRegister) throw new InvalidOperationException();
      this.register = firstRegister;
    }
  
    public virtual int getRegister(int index) {
      if(index < 0 || index >= values.Count) throw new IndexOutOfRangeException();
      if(register == -1) throw new InvalidOperationException();
      return register + index;
    }
  
    public virtual int getLastRegister() {
      return getRegister(values.Count - 1);
    }
  
    public virtual Expression getValue(int target) {
      int index = 0;
      foreach(Target t in targets) { UnluacAbort.Check();
        if(t.isLocal() && t.getIndex() == target) {
          return values[index];
        }
        index++;
      }
      throw new InvalidOperationException();
    }
  
    public virtual void replaceValue(int target, Expression value) {
      int index = 0;
      foreach(Target t in targets) { UnluacAbort.Check();
        if(t.isLocal() && t.getIndex() == target) {
          values[index] = value;
          //lines[index] = line;
          return;
        }
        index++;
      }
      throw new InvalidOperationException();
    }
  
    public virtual bool assignListEquals(List<Declaration> decls) {
      if(decls.Count != targets.Count) return false;
      foreach(Target target in targets) { UnluacAbort.Check();
        bool found = false;
        foreach(Declaration decl in decls) { UnluacAbort.Check();
          if(target.isDeclaration(decl)) {
            found = true;
            break;
          }
        }
        if(!found) return false;
      }
      return true;
    }
  
    public virtual void declare(int declareStart) {
      _declare = true;
      this.declareStart = declareStart;
    }
  
    public virtual bool isDeclaration() {
      return _declare;
    }
  
    public virtual bool assigns(Declaration decl) {
      foreach(Target target in targets) { UnluacAbort.Check();
        if(target.isDeclaration(decl)) return true;
      }
      return false;
    }
  
    public virtual bool canDeclare(List<Declaration> locals) {
      foreach(Target target in targets) { UnluacAbort.Check();
        bool isNewLocal = false;
        foreach(Declaration decl in locals) { UnluacAbort.Check();
          if(target.isDeclaration(decl)) {
            isNewLocal = true;
            break;
          }
        }
        if(!isNewLocal) {
          return false;
        }
      }
      return true;
    }
  
      public override void print(Decompiler d, Output @out) {
      if(!targets.isEmpty()) {
        bool functionSugar = false;
        if(targets.Count == 1 && values.Count == 1 && values[0].isClosure() && targets[0].isFunctionName()) {
          Expression closure = values[0];
          //comment = "" + declareStart + " >= " + closure.closureUpvalueLine();
          //Console.WriteLine("" + declareStart + " >= " + closure.closureUpvalueLine());
          // This check only works in Lua version 0x51
          if(!_declare || declareStart >= closure.closureUpvalueLine()) {
            functionSugar = true;
          }
          if(targets[0].isLocal() && closure.isUpvalueOf(targets[0].getIndex())) {
            functionSugar = true;
          }
          //if(closure.isUpvalueOf(targets[0].))
        }
        if(functionSugar) {
          @out.paragraph();
        }
        if(_declare) {
          @out.print("local ");
        }
        if(!functionSugar) {
          targets[0].print(d, @out, _declare);
          for(int i = 1; i < targets.Count; i++) { UnluacAbort.Check();
            @out.print(", ");
            targets[i].print(d, @out, _declare);
          }
          if(!_declare || !allnil) {
            @out.print(" = ");
          
            List<Expression> expressions = new List<Expression>();
          
            int size = values.Count;
            if(size >= 2 && values[size - 1].isNil() && (lines[size - 1] == values[size - 1].getConstantLine() || values[size - 1].getConstantLine() == -1)) {
            
              expressions.addAll(values);
            
            } else {
          
              bool include = false;
              for(int i = size - 1; i >= 0; i--) { UnluacAbort.Check();
                Expression value = values[i];
                if(include || !value.isNil() || value.getConstantIndex() != -1) {
                  include = true;
                }
                if(include) {
                  expressions.addFirst(value);
                }
              }
            
              if(expressions.isEmpty() && !_declare) {
                expressions.addAll(values);
              }
            }
          
            Expression.printSequence(d, @out, expressions, false, targets.Count > expressions.Count);
          }
        } else {
          values[0].printClosure(d, @out, targets[0]);
          @out.paragraph();
        }
        if(comment != null) {
          @out.print(" -- ");
          @out.print(comment);
        }
      }
    }
  
  }
}
