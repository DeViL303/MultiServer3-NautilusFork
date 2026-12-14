// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class LConstantType : BObjectType<LObject>
  {
    public override LObject parse(ByteBuffer buffer, BHeader header) {
      int typecode = 0xFF & buffer.get();
      Type type = header.typemap.get(typecode);
      if(header.debug) {
        Console.WriteLine("-- parsing <constant>, type " + typecode + " is " + (type == null ? "unknown" : type.ToString()));
      }
      if(type == null) {
        throw new Exception("unmapped type code " + typecode);
      }
      switch(type.ordinal) {
        case Type.O_NIL:
          return LNil.NIL;
        case Type.O_BOOLEAN:
          return header.@bool.parse(buffer, header);
        case Type.O_FALSE:
          return LBoolean.LFALSE;
        case Type.O_TRUE:
          return LBoolean.LTRUE;
        case Type.O_NUMBER:
          return header.number.parse(buffer, header);
        case Type.O_FLOAT:
          return header.lfloat.parse(buffer, header);
        case Type.O_INTEGER:
          return header.linteger.parse(buffer, header);
        case Type.O_STRING:
        case Type.O_SHORT_STRING:
          return header.@string.parse(buffer, header);
        case Type.O_LONG_STRING: {
          LString s = header.@string.parse(buffer, header);
          s.islong = true;
          return s;
        }
        default:
          throw new InvalidOperationException();
      }
    }
  }
}
