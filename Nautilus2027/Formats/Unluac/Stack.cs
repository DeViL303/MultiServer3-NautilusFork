// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class Stack<T>
  {
    private readonly List<T> data;

    public Stack() {
      data = new List<T>();
    }

    public bool isEmpty() {
      return data.Count == 0;
    }

    public T peek() {
      return JavaUtil.Get(data, data.Count - 1);
    }

    public T peek(int i) {
      return JavaUtil.Get(data, data.Count - 1 - i);
    }

    public T pop() {
      return JavaUtil.RemoveAt(data, data.Count - 1);
    }

    public void push(T item) {
      if (data.Count > 65536) {
        throw new IndexOutOfRangeException("Trying to push more than 65536 items!");
      }
      data.Add(item);
    }

    public int size() {
      return data.Count;
    }

    /// <summary>The first-pass translation turns Java size() into Count.</summary>
    public int Count => data.Count;

    public void reverse() {
      data.Reverse();
    }
  }
}
