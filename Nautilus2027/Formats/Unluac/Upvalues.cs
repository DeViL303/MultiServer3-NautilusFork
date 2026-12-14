// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class Upvalues {

    private LUpvalue[] upvalues;
  
    public Upvalues(LFunction func, Declaration[] parentDecls, int line) {
      this.upvalues = func.upvalues;
      foreach(LUpvalue upvalue in upvalues) {
        if(upvalue.name == null || upvalue.name.isEmpty()) {
          if(upvalue.instack) {
            if(parentDecls != null) {
              foreach(Declaration decl in parentDecls) {
                if(decl.register == upvalue.idx && line >= decl.begin && line < decl.end) {
                  upvalue.name = decl.name;
                  break;
                }
              }
            }
          } else {
            LUpvalue[] parentvals = func.parent.upvalues;
            if(upvalue.idx >= 0 && upvalue.idx < parentvals.Length) {
              upvalue.name = parentvals[upvalue.idx].name;
            }
          }
        }
      }
    }
  
    public virtual string getName(int index) {
      if(index < upvalues.Length && upvalues[index].name != null && !upvalues[index].name.isEmpty()) {
        return upvalues[index].name;
      } else {
        //TODO: SET ERROR
        return "_UPVALUE" + index + "_";
      }
    }
  
    public virtual UpvalueExpression getExpression(int index) {
      return new UpvalueExpression(getName(index));
    }
  
  }
}
