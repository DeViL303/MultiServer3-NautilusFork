// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class LHeader : BObject
  {
    public enum LEndianness {
      BIG,
      LITTLE,
    }

    public readonly int format;
    public readonly LEndianness endianness;
    public readonly BIntegerType integer;
    public readonly BIntegerType sizeT;
    public readonly LBooleanType @bool;
    public readonly LNumberType number;
    public readonly LNumberType linteger;
    public readonly LNumberType lfloat;
    public readonly LStringType @string;
    public readonly LConstantType constant;
    public readonly LAbsLineInfoType abslineinfo;
    public readonly LLocalType local;
    public readonly LUpvalueType upvalue;
    public readonly LFunctionType function;
    public readonly CodeExtract extractor;

    public LHeader(int format, LEndianness endianness, BIntegerType integer, BIntegerType sizeT, LBooleanType @bool, LNumberType number, LNumberType linteger, LNumberType lfloat, LStringType @string, LConstantType constant, LAbsLineInfoType abslineinfo, LLocalType local, LUpvalueType upvalue, LFunctionType function, CodeExtract extractor) {
      this.format = format;
      this.endianness = endianness;
      this.integer = integer;
      this.sizeT = sizeT;
      this.@bool = @bool;
      this.number = number;
      this.linteger = linteger;
      this.lfloat = lfloat;
      this.@string = @string;
      this.constant = constant;
      this.abslineinfo = abslineinfo;
      this.local = local;
      this.upvalue = upvalue;
      this.function = function;
      this.extractor = extractor;
    }
  }
}
