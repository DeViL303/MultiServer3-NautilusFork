// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class Output
  {
    private readonly OutputProvider @out;
    private int indentationLevel = 0;
    private int position = 0;
    private bool _start = true;
    private bool _paragraph = false;

    /// <summary>Java's default writes to System.out with the platform line separator; this port always uses "\n".</summary>
    private sealed class StdoutProvider : OutputProvider
    {
      private readonly System.IO.Stream s = Console.OpenStandardOutput();
      public void print(string str) { foreach (char c in str) s.WriteByte((byte)c); }
      public void print(sbyte b) { s.WriteByte((byte)b); }
      public void println() { s.WriteByte((byte)'\n'); }
      public void finish() { s.Flush(); }
    }

    public Output() : this(new StdoutProvider()) { }

    public Output(OutputProvider @out) {
      this.@out = @out;
    }

    public void indent() {
      _start = true;
      indentationLevel += 2;
    }

    public void dedent() {
      _paragraph = false;
      indentationLevel -= 2;
    }

    public void paragraph() {
      _paragraph = true;
    }

    public int getIndentationLevel() {
      return indentationLevel;
    }

    public int getPosition() {
      return position;
    }

    public void setIndentationLevel(int indentationLevel) {
      this.indentationLevel = indentationLevel;
    }

    private void start() {
      if(position == 0) {
        for(int i = indentationLevel; i != 0; i--) {
          @out.print(" ");
          position++;
        }
        if(_paragraph && !_start) {
          _paragraph = false;
          @out.println();
          position = 0;
          start();
        }
      }
      _start = false;
    }

    public void print(string s) {
      start();
      for(int i = 0; i < s.Length; i++) {
        @out.print(unchecked((sbyte) s[i]));
      }
      position += s.Length;
    }

    public void print(sbyte b) {
      start();
      @out.print(b);
      position += 1;
    }

    public void println() {
      start();
      @out.println();
      position = 0;
    }

    public void println(string s) {
      print(s);
      println();
    }

    public void finish() {
      @out.finish();
    }
  }
}
