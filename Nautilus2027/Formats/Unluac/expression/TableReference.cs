// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class TableReference : Expression {

    private Expression table;
    private Expression index;
  
    public TableReference(Expression table, Expression index) : base(PRECEDENCE_ATOMIC) {
      this.table = table;
      this.index = index;
    }

      public override void walk(Walker w) {
      w.visitExpression(this);
      table.walk(w);
      index.walk(w);
    }
  
      public override int getConstantIndex() {
      return Math.Max(table.getConstantIndex(), index.getConstantIndex());
    }
  
      public override void print(Decompiler d, Output @out) {
      bool isGlobal = table.isEnvironmentTable(d) && index.isIdentifier();
      if(!isGlobal) {
        if(table.isUngrouped()) {
          @out.print("(");
          table.print(d, @out);
          @out.print(")");
        }
        else
        {
          table.print(d, @out);
        }
      }
      if(index.isIdentifier()) {
        if(!isGlobal) {
          @out.print(".");
        }
        @out.print(index.asName());
      } else {
        @out.print("[");
        index.printBraced(d, @out);
        @out.print("]");
      }
    }

      public override bool isDotChain() {
      return index.isIdentifier() && table.isDotChain();
    }
  
      public override bool isMemberAccess() {
      return index.isIdentifier();
    }
  
      public override bool beginsWithParen() {
      return table.isUngrouped() || table.beginsWithParen();
    }
  
      public override Expression getTable() {
      return table;
    }
  
      public override string getField() {
      return index.asName();
    }

  
  }
}
