// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class TableSet : Operation {
  
    private Expression table;
    private Expression index;
    private Expression value;
    private bool isTable;
    private int timestamp;
  
    public TableSet(int line, Expression table, Expression index, Expression value, bool isTable, int timestamp) : base(line) {
      this.table = table;
      this.index = index;
      this.value = value;
      this.isTable = isTable;
      this.timestamp = timestamp;
    }

      public override List<Statement> process(Registers r, Block block) {
      // .isTableLiteral() is sufficient when there is debugging info
      if(!r.isNoDebug && table.isTableLiteral() && (value.isMultiple() || table.isNewEntryAllowed())) {
        table.addEntry(new TableLiteral.Entry(index, value, !isTable, timestamp));
        return new List<Statement>();
      } else {
        return JavaUtil.asList<Statement>(new Assignment(new TableTarget(table, index), value, line));
      }
    }

  }
}
