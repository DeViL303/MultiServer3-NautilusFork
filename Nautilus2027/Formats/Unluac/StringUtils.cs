// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Text;

namespace Nautilus2027.Unluac
{
  public static class StringUtils
  {
    public static string toPrintString(string s) {
      return toPrintString(s, -1);
    }

    public static string toPrintString(string s, int limit) {
      if(s == null) return "null";
      if(limit < 0) limit = s.Length;
      limit = Math.Min(limit, s.Length);
      StringBuilder b = new StringBuilder();
      b.Append('"');
      for(int i = 0; i < limit; i++) { UnluacAbort.Check();
        char c = s[i];
        int ci = (int)c;
        if(c == '"') {
          b.Append("\\\"");
        } else if(c == '\\') {
          b.Append("\\\\");
        } else if(ci >= 32 && ci <= 126) {
          b.Append(c);
        } else if(c == '\n') {
          b.Append("\\n");
        } else if(c == '\t') {
          b.Append("\\t");
        } else if(c == '\r') {
          b.Append("\\r");
        } else if(c == '\b') {
          b.Append("\\b");
        } else if(c == '\f') {
          b.Append("\\f");
        } else if(ci == 11) {
          b.Append("\\v");
        } else if(ci == 7) {
          b.Append("\\a");
        } else {
          b.Append("\\x").Append(ci.ToString("x2"));   // Java: String.format("\\x%02x", ci)
        }
      }
      b.Append('"');
      return b.ToString();
    }

    public static string fromPrintString(string s) {
      if(s.Equals("null")) return null;
      if(s[0] != '"') throw new InvalidOperationException("Bad string " + s);
      if(s[s.Length - 1] != '"') throw new InvalidOperationException("Bad string " + s);
      StringBuilder b = new StringBuilder();
      for(int i = 1; i < s.Length - 1; /* nothing */) { UnluacAbort.Check();
        char c = s[i++];
        if(c == '\\') {
          if(i < s.Length - 1) {
            c = s[i++];
            if(c == '"') {
              b.Append('"');
            } else if(c == '\\') {
              b.Append('\\');
            } else if(c == 'n') {
              b.Append('\n');
            } else if(c == 't') {
              b.Append('\t');
            } else if(c == 'r') {
              b.Append('\r');
            } else if(c == 'b') {
              b.Append('\b');
            } else if(c == 'f') {
              b.Append('\f');
            } else if(c == 'v') {
              b.Append((char) 11);
            } else if(c == 'a') {
              b.Append((char) 7);
            } else if(c == 'x') {
              if(i + 1 < s.Length - 1) {
                string digits = s.Substring(i, 2);
                i += 2;
                b.Append((char) Convert.ToInt32(digits, 16));
              } else {
                return null; // error
              }
            } else {
              return null; // error
            }
          } else {
            return null; // error
          }
        } else {
          b.Append(c);
        }
      }
      return b.ToString();
    }
  }
}
