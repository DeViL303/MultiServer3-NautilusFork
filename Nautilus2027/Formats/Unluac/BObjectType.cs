// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace Nautilus2027.Unluac
{
  // The write side (used only by unluac's assembler) is not ported.
  public abstract class BObjectType<T> where T : BObject
  {
    public abstract T parse(ByteBuffer buffer, BHeader header);

    public BList<T> parseList(ByteBuffer buffer, BHeader header) {
      return parseList(buffer, header, Version.ListLengthMode.STRICT, null);
    }

    public BList<T> parseList(ByteBuffer buffer, BHeader header, Version.ListLengthMode mode) {
      return parseList(buffer, header, mode, null);
    }

    public BList<T> parseList(ByteBuffer buffer, BHeader header, Version.ListLengthMode mode, BInteger knownLength) {
      BInteger length = header.integer.parse(buffer, header);
      switch(mode) {
        case Version.ListLengthMode.STRICT:
          break;
        case Version.ListLengthMode.ALLOW_NEGATIVE:
          if(length.signum() < 0) length = new BInteger(0);
          break;
        case Version.ListLengthMode.IGNORE:
          if(knownLength == null) throw new InvalidOperationException();
          if(length.signum() != 0) length = knownLength;
          break;
      }
      return parseList(buffer, header, length);
    }

    public BList<T> parseList(ByteBuffer buffer, BHeader header, BInteger length) {
      List<T> values = new List<T>();
      length.iterate(() => values.Add(parse(buffer, header)));
      return new BList<T>(length, values);
    }
  }
}
