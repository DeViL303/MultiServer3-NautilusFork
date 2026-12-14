// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  // Strings are read byte-for-char (ISO-8859-1), as in the Java original.
  public abstract class LStringType : BObjectType<LString>
  {
    public static LStringType get(Version.StringType type) {
      switch(type) {
        case Version.StringType.LUA50: return new LStringType50();
        case Version.StringType.LUA53: return new LStringType53();
        case Version.StringType.LUA54: return new LStringType54();
        default: throw new InvalidOperationException();
      }
    }

    protected readonly StringBuilder b = new StringBuilder();
  }

  class LStringType50 : LStringType
  {
    public override LString parse(ByteBuffer buffer, BHeader header) {
      BInteger sizeT = header.sizeT.parse(buffer, header);
      StringBuilder b = this.b;
      b.Length = 0;
      sizeT.iterate(() => b.Append((char) (0xFF & buffer.get())));
      if(b.Length == 0) {
        return LString.NULL;
      } else {
        char last = b[b.Length - 1];
        b.Remove(b.Length - 1, 1);
        string s = b.ToString();
        if(header.debug) {
          Console.WriteLine("-- parsed <string> \"" + s + "\"");
        }
        return new LString(s, last);
      }
    }
  }

  class LStringType53 : LStringType
  {
    public override LString parse(ByteBuffer buffer, BHeader header) {
      BInteger sizeT;
      int size = 0xFF & buffer.get();
      if(size == 0) {
        return LString.NULL;
      } else if(size == 0xFF) {
        sizeT = header.sizeT.parse(buffer, header);
      } else {
        sizeT = new BInteger(size);
      }
      StringBuilder b = this.b;
      b.Length = 0;
      bool first = true;
      sizeT.iterate(() => {
        if(!first) {
          b.Append((char) (0xFF & buffer.get()));
        } else {
          first = false;
        }
      });
      string s = b.ToString();
      if(header.debug) {
        Console.WriteLine("-- parsed <string> \"" + s + "\"");
      }
      return new LString(s);
    }
  }

  class LStringType54 : LStringType
  {
    public override LString parse(ByteBuffer buffer, BHeader header) {
      BInteger sizeT = header.sizeT.parse(buffer, header);
      if(sizeT.asInt() == 0) {
        return LString.NULL;
      }
      StringBuilder b = this.b;
      b.Length = 0;
      bool first = true;
      sizeT.iterate(() => {
        if(!first) {
          b.Append((char) (0xFF & buffer.get()));
        } else {
          first = false;
        }
      });
      string s = b.ToString();
      if(header.debug) {
        Console.WriteLine("-- parsed <string> \"" + s + "\"");
      }
      return new LString(s);
    }
  }
}
