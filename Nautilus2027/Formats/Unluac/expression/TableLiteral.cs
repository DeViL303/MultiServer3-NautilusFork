// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public class TableLiteral : Expression {

    public class Entry : IComparable<Entry> {
    
      public Expression key;
      public Expression value;
      public bool isList;
      public int timestamp;
      internal bool hash;
    
      public Entry(Expression key, Expression value, bool isList, int timestamp) {
        this.key = key;
        this.value = value;
        this.isList = isList;
        this.timestamp = timestamp;
      }
    
      public int CompareTo(Entry other) => compareTo(other);

      public virtual int compareTo(Entry e) {
        return timestamp.CompareTo(e.timestamp);
      }
    }
  
    private List<Entry> entries;
  
    private bool isObject = true;
    private bool isList = true;
    private int listLength = 1;
  
    private int hashSize;
    private int hashCount;
  
    public TableLiteral(int arraySize, int hashSize) : base(PRECEDENCE_ATOMIC) {
      entries = new List<Entry>(arraySize + hashSize);
      this.hashSize = hashSize;
      hashCount = 0;
    }

      public override void walk(Walker w) {
      JavaUtil.StableSort(entries);
      w.visitExpression(this);
      bool lastEntry = false;
      foreach(Entry entry in entries) { UnluacAbort.Check();
        entry.key.walk(w);
        if(!lastEntry) {
          entry.value.walk(w);
          if(entry.value.isMultiple()) {
            lastEntry = true;
          }
        }
      }
    }
  
      public override int getConstantIndex() {
      int index = -1;
      foreach(Entry entry in entries) { UnluacAbort.Check();
        index = Math.Max(entry.key.getConstantIndex(), index);
        index = Math.Max(entry.value.getConstantIndex(), index);
      }
      return index;
    }
  
      public override void print(Decompiler d, Output @out) {
      listLength = 1;
      if(entries.isEmpty()) {
        @out.print("{}");
      } else {
        bool lineBreak = isList && entries.Count > 5 || isObject && entries.Count > 2 || !isObject;
        //Console.WriteLine(" -- " + (isList && entries.Count > 5));
        //Console.WriteLine(" -- " + (isObject && entries.Count > 2));
        //Console.WriteLine(" -- " + (!isObject));
        if(!lineBreak) {
          foreach(Entry entry in entries) { UnluacAbort.Check();
            Expression value = entry.value;
            if(!(value.isBrief())) {
              lineBreak = true;
              break;
            }
          }
        }
        @out.print("{");
        if(lineBreak) {
          @out.println();
          @out.indent();
        }
        printEntry(d, 0, @out);
        if(!entries[0].value.isMultiple()) {
          for(int index = 1; index < entries.Count; index++) { UnluacAbort.Check();
            @out.print(",");
            if(lineBreak) {
              @out.println();
            } else {
              @out.print(" ");
            }
            printEntry(d, index, @out);
            if(entries[index].value.isMultiple()) {
              break;
            }
          }
        }
        if(lineBreak) {
          @out.println();
          @out.dedent();
        }
        @out.print("}");     
      }    
    }
  
    private void printEntry(Decompiler d, int index, Output @out) {
      Entry entry = entries[index];
      Expression key = entry.key;
      Expression value = entry.value;
      bool isList = entry.isList;
      bool multiple = index + 1 >= entries.Count || value.isMultiple();
      if(isList && key.isInteger() && listLength == key.asInteger()) {
        if(multiple) {
          value.printMultiple(d, @out);
        } else {
          value.print(d, @out);
        }
        listLength++;
      } else if(entry.hash/*isObject && key.isIdentifier()*/) {
        @out.print(key.asName());
        @out.print(" = ");
        value.print(d, @out);
      } else {
        @out.print("[");
        key.printBraced(d, @out);
        @out.print("] = ");
        value.print(d, @out);
      }
    }
  
      public override bool isTableLiteral() {
      return true;
    }
  
      public override bool isUngrouped() {
      return true;
    }
  
      public override bool isNewEntryAllowed() {
      return true;
    }
  
      public override void addEntry(Entry entry) {
      if(hashCount < hashSize && entry.key.isIdentifier()) {
        entry.hash = true;
        hashCount++;
      }
      entries.Add(entry);
      isObject = isObject && (entry.isList || entry.key.isIdentifier());
      isList = isList && entry.isList;
    }
  
      public override bool isBrief() {
      return false;
    }
    
  }
}
