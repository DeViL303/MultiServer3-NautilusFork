// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class LBooleanType : BObjectType<LBoolean>
  {
    public override LBoolean parse(ByteBuffer buffer, BHeader header) {
      int value = buffer.get();
      if((value & unchecked((int)0xFFFFFFFE)) != 0) {
        throw new InvalidOperationException();
      } else {
        LBoolean @bool = value == 0 ? LBoolean.LFALSE : LBoolean.LTRUE;
        if(header.debug) {
          Console.WriteLine("-- parsed <bool> " + @bool);
        }
        return @bool;
      }
    }
  }
}
