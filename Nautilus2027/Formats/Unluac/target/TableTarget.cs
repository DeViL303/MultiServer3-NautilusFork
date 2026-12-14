// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class TableTarget : Target {

    private Expression table;
    private Expression index;
  
    public TableTarget(Expression table, Expression index) {
      this.table = table;
      this.index = index;
    }

      public override void walk(Walker w) {
      table.walk(w);
      index.walk(w);
    }
  
      public override void print(Decompiler d, Output @out, bool declare) {
      new TableReference(table, index).print(d, @out);
    }
  
      public override void printMethod(Decompiler d, Output @out) {
      table.print(d, @out);
      @out.print(":");
      @out.print(index.asName());
    }
  
      public override bool isFunctionName() {
      if(!index.isIdentifier()) {
        return false;
      }
      if(!table.isDotChain()) {
        return false;
      }
      return true;
    }
  
      public override bool beginsWithParen() {
      return table.isUngrouped() || table.beginsWithParen();
    }
  
  }
}
