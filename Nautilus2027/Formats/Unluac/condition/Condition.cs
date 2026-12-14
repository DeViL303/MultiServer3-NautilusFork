// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public interface Condition {
  
    public enum OperandType {
      R,
      RK,
      K,
      I,
      F,
    }
  
    public class Operand {
    
      public Operand(OperandType type, int value) {
        this.type = type;
        this.value = value;
      }
    
      public virtual Expression asExpression(Registers r, int line) {
        switch(type) {
        case OperandType.R: return r.getExpression(this.value, line);
        case OperandType.RK: return r.getKExpression(this.value, line);
        case OperandType.K: return r.getFunction().getConstantExpression(this.value);
        case OperandType.I: return ConstantExpression.createInteger(this.value);
        case OperandType.F: return ConstantExpression.createDouble((double) this.value);
        default: throw new InvalidOperationException();
        }
      }
    
      public virtual bool isRegister(Registers r) {
        switch(type) {
        case OperandType.R: return true;
        case OperandType.RK: return !r.isKConstant(this.value);
        case OperandType.K: return false;
        case OperandType.I: return false;
        case OperandType.F: return false;
        default: throw new InvalidOperationException();
        }
      }
    
      public virtual int getUpdated(Registers r, int line) {
        switch(type) {
        case OperandType.R: return r.getUpdated(this.value, line);
        case OperandType.RK:
          if(r.isKConstant(this.value)) throw new InvalidOperationException();
          return r.getUpdated(this.value, line);
        default: throw new InvalidOperationException();
        }
      }
    
      public OperandType type;
      public int value;
    
    }
  
    Condition inverse();
  
    bool invertible();
  
    int register();
  
    bool isRegisterTest();
  
    bool isOrCondition();
  
    bool isSplitable();
  
    Condition[] split();
  
    Expression asExpression(Registers r);
  
  
  }
}
