// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class BList<T> : BObject where T : BObject
  {
    public readonly BInteger length;
    private readonly List<T> values;

    public BList(BInteger length, List<T> values) {
      this.length = length;
      this.values = values;
    }

    public T get(int index) {
      return JavaUtil.Get(values, index);
    }

    public IEnumerator<T> iterator() {
      return values.GetEnumerator();
    }

    public T[] asArray(T[] array) {
      int i = 0;
      length.iterate(() => { array[i] = JavaUtil.Get(values, i); i++; });
      return array;
    }
  }
}
