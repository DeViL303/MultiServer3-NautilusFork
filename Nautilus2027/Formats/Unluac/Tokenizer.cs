// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  /// <summary>Token reader for user type/op map files (unluac.assemble.Tokenizer); reads bytes as chars.</summary>
  public class Tokenizer
  {
    private readonly StringBuilder b;
    private readonly byte[] data;
    private int pos;

    public Tokenizer(byte[] data) {
      this.data = data;
      b = new StringBuilder();
    }

    /// <summary>Java Character.isWhitespace for the byte range.</summary>
    private static bool IsJavaWhitespace(char c) => (c >= 9 && c <= 13) || (c >= 28 && c <= 32);

    public string next() {
      b.Length = 0;

      bool inToken = false;
      bool inString = false;
      bool inComment = false;
      bool isLPrefix = false;
      bool inEscape = false;

      for(;;) {
        int code = pos < data.Length ? data[pos++] : -1;
        if(code == -1) break;
        char c = (char)code;
        if(inString) {
          if(c == '\\' && !inEscape) {
            inEscape = true;
            b.Append(c);
          } else if(c == '"' && !inEscape) {
            b.Append(c);
            break;
          } else {
            inEscape = false;
            b.Append(c);
          }
        } else if(inComment) {
          if(c == '\n' || c == '\r') {
            inComment = false;
            if(inToken) {
              break;
            }
          }
        } else if(c == ';') {
          inComment = true;
        } else if(IsJavaWhitespace(c)) {
          if(inToken) {
            break;
          }
        } else {
          if((!inToken || isLPrefix) && c == '"') {
            inString = true;
          } else if(!inToken && c == 'L') {
            isLPrefix = true;
          } else {
            isLPrefix = false;
          }
          inToken = true;
          b.Append(c);
        }
      }

      if(b.Length == 0) {
        return null;
      } else {
        return b.ToString();
      }
    }
  }
}
