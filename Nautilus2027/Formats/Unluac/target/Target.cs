// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  abstract public class Target {

    abstract public void walk(Walker w);
  
    abstract public void print(Decompiler d, Output @out, bool declare);
  
    abstract public void printMethod(Decompiler d, Output @out);
  
    public virtual bool isDeclaration(Declaration decl) {
      return false;
    }
  
    public virtual bool isLocal() {
      return false;
    }
  
    public virtual int getIndex() {
      throw new InvalidOperationException();
    }
  
    public virtual bool isFunctionName() {
      return true;
    }
  
    public virtual bool beginsWithParen() {
      return false;
    }
  
  }
}
