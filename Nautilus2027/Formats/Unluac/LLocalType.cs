// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class LLocalType : BObjectType<LLocal>
  {
    public override LLocal parse(ByteBuffer buffer, BHeader header) {
      LString name = header.@string.parse(buffer, header);
      BInteger start = header.integer.parse(buffer, header);
      BInteger end = header.integer.parse(buffer, header);
      if(header.debug) {
        Console.WriteLine("-- parsing local, name: " + name + " from " + start.asInt() + " to " + end.asInt());
      }
      return new LLocal(name, start, end);
    }
  }
}
