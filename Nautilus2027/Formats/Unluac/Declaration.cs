// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class Declaration {

    public string name;
    public int begin;
    public int end;
    public int register;
    public bool tbc;
  
    /**
     * Whether this is an invisible for-loop book-keeping variable.
     */
    public bool forLoop = false;
  
    /**
     * Whether this is an explicit for-loop declared variable.
     */
    public bool forLoopExplicit = false;
  
    public Declaration(LLocal local, Code code) {
      int adjust = 0;
      if(local.start >= 1) {
        Op op = code.op(local.start);
        if(op == Op.MMBIN || op == Op.MMBINI || op == Op.MMBINK || op == Op.EXTRAARG) {
          adjust--;
        }
      }
      this.name = local.ToString();
      this.begin = local.start + adjust;
      this.end = local.end;
      this.tbc = false;
    }
  
    public Declaration(string name, int begin, int end) {
      this.name = name;
      this.begin = begin;
      this.end = end;
    }
  
    public virtual bool isSplitBy(int line, int begin, int end) {
      int scopeEnd = end - 1;
      if(begin == end) begin = begin - 1;
      return this.begin >= line && this.begin < begin
        || this.end >= line && this.end < begin
        || this.begin < begin && this.end >= begin && this.end < scopeEnd
        || this.begin >= begin && this.begin <= scopeEnd && this.end > scopeEnd;
    }
  
  }
}
