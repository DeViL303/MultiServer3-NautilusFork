// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class FinalSetCondition : Condition {

    public enum Type {
      NONE,
      REGISTER,
      VALUE,
    }
  
    public int line;
    private int _register;
    public Type type;
  
    public FinalSetCondition(int line, int register) {
      this.line = line;
      this._register = register;
      this.type = Type.NONE;
      if(_register < 0) {
        throw new InvalidOperationException();
      }
    }
  
    public Condition inverse() {
      return new NotCondition(this);
    }

    public bool invertible() {
      return false;
    }
  
    public int register() {
      return _register;
    }

    public bool isRegisterTest() {
      return false;
    }
  
    public bool isOrCondition() {
      return false;
    }
  
    public bool isSplitable() {
      return false;
    }
  
    public Condition[] split() {
      throw new InvalidOperationException();
    }
  
    public Expression asExpression(Registers r) {
      Expression expr;
      switch(type) {
        case Type.REGISTER:
          expr = r.getExpression(_register, line + 1);
          break;
        case Type.VALUE:
          expr = r.getValue(_register, line + 1);
          break;
        case Type.NONE:
        default:
          expr = ConstantExpression.createDouble(_register + ((double)line) / 100.0);
          break;
      }
      if(expr == null) {
        throw new InvalidOperationException();
      }
      return expr;
    }
  
    public override string ToString() {
      return "(" + _register + ")";
    }
  
  }
}
