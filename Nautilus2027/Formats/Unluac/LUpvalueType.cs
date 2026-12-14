// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public abstract class LUpvalueType : BObjectType<LUpvalue>
  {
    public static LUpvalueType get(Version.UpvalueType type) {
      switch(type) {
        case Version.UpvalueType.LUA50: return new LUpvalueType50();
        case Version.UpvalueType.LUA54: return new LUpvalueType54();
        default: throw new InvalidOperationException();
      }
    }
  }

  class LUpvalueType50 : LUpvalueType
  {
    public override LUpvalue parse(ByteBuffer buffer, BHeader header) {
      LUpvalue upvalue = new LUpvalue();
      upvalue.instack = buffer.get() != 0;
      upvalue.idx = 0xFF & buffer.get();
      upvalue.kind = -1;
      return upvalue;
    }
  }

  class LUpvalueType54 : LUpvalueType
  {
    public override LUpvalue parse(ByteBuffer buffer, BHeader header) {
      LUpvalue upvalue = new LUpvalue();
      upvalue.instack = buffer.get() != 0;
      upvalue.idx = 0xFF & buffer.get();
      upvalue.kind = 0xFF & buffer.get();
      return upvalue;
    }
  }
}
