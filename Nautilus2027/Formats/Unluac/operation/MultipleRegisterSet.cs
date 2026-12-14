// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class MultipleRegisterSet : Operation {

    public int registerFirst;
    public int registerLast;
    public Expression value;
  
    public MultipleRegisterSet(int line, int registerFirst, int registerLast, Expression value) : base(line) {
      this.registerFirst = registerFirst;
      this.registerLast = registerLast;
      this.value = value;
    }

      public override List<Statement> process(Registers r, Block block) {
      int count = 0;
      Assignment assignment = new Assignment();
      for(int register = registerFirst; register <= registerLast; register++) {
        r.setValue(register, line, value);
        if(r.isAssignable(register, line)) {
          assignment.addLast(r.getTarget(register, line), value, line);
          count++;
        }
      }
      if(count > 0) {
        return JavaUtil.asList<Statement>(assignment);
      } else {
        return new List<Statement>();
      }
    }
  }
}
