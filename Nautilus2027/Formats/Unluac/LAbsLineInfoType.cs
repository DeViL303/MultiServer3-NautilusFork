// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class LAbsLineInfoType : BObjectType<LAbsLineInfo>
  {
    public override LAbsLineInfo parse(ByteBuffer buffer, BHeader header) {
      int pc = header.integer.parse(buffer, header).asInt();
      int line = header.integer.parse(buffer, header).asInt();
      return new LAbsLineInfo(pc, line);
    }
  }
}
