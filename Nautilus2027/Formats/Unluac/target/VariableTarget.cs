// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class VariableTarget : Target {

    public Declaration decl;
  
    public VariableTarget(Declaration decl) {
      this.decl = decl;
    }
  
      public override void walk(Walker w) {}
  
      public override void print(Decompiler d, Output @out, bool declare) {
      @out.print(decl.name);
      if(declare && decl.tbc) {
        @out.print(" <close>");
      }
    }
  
      public override void printMethod(Decompiler d, Output @out) {
      throw new InvalidOperationException();
    }
  
      public override bool isDeclaration(Declaration decl) {
      return this.decl == decl;
    }  
  
      public override bool isLocal() {
      return true;
    }
  
      public override int getIndex() {
      return decl.register;
    }
  
    public override bool Equals(object obj) {
      if(obj is VariableTarget) {
        VariableTarget t = (VariableTarget) obj;
        return decl == t.decl;
      } else {
        return false;
      }
    }
  
  }
}
