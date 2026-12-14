// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class TestCondition : Condition {

    private int line;
    private int _register;
  
    public TestCondition(int line, int register) {
      this.line = line;
      this._register = register;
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
      return true;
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
      return r.getExpression(_register, line);
    }
  
    public override string ToString() {
      return "(" + _register + ")";
    }
  
  }
}
