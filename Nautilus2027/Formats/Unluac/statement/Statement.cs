// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  abstract public class Statement {

    /**
     * Prints @out a sequences of statements on separate lines. Correctly
     * informs the last statement that it is last in a block.
     */
    public static void printSequence(Decompiler d, Output @out, List<Statement> stmts) {
      int n = stmts.Count;
      for(int i = 0; i < n; i++) {
        bool last = (i + 1 == n);
        Statement stmt = stmts[i];
        if(stmt.beginsWithParen() && (i > 0 || d.getVersion().allowpreceedingsemicolon.get())) {
          @out.print(";");
        }
        if(last) {
          stmt.printTail(d, @out);
        } else {
          stmt.print(d, @out);
        }
        if(!stmt.suppressNewline()) {
          @out.println();
        }
      }
    }
    
    abstract public void print(Decompiler d, Output @out);
  
    public virtual void printTail(Decompiler d, Output @out) {
      print(d, @out);
    }
  
    public string comment;
  
    public virtual void addComment(string comment) {
      this.comment = comment;
    }
  
    public abstract void walk(Walker w);
  
    public virtual bool beginsWithParen() {
      return false;
    }
  
    public virtual bool suppressNewline() {
      return false;
    }
  
    public virtual bool useConstant(Function f, int index) {
      return false;
    }
  
  }
}
