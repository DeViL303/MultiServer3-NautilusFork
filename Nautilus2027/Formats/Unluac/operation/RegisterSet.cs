// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class RegisterSet : Operation {

    public int register;
    public Expression value;
  
    public RegisterSet(int line, int register, Expression value) : base(line) {
      this.register = register;
      this.value = value;
      /*
      if(value.isMultiple()) {
        Console.WriteLine("-- multiple @" + register);
      }
      */
    }

      public override List<Statement> process(Registers r, Block block) {
      //Console.WriteLine("-- processing register set " + register + "@" + line);
      r.setValue(register, line, value);
      /*
      if(value.isMultiple()) {
        Console.WriteLine("-- process multiple @" + register);
      }
      */
      if(r.isAssignable(register, line)) {
        //Console.WriteLine("-- assignment!");
        return JavaUtil.asList<Statement>(new Assignment(r.getTarget(register, line), value, line));
      } else {
        return new List<Statement>();
      }
    }
  
  }
}
