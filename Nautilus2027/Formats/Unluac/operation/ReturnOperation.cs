// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class ReturnOperation : Operation {

    private Expression[] values;
  
    public ReturnOperation(int line, Expression value) : base(line) {
      values = new Expression[1];
      values[0] = value;
    }
  
    public ReturnOperation(int line, Expression[] values) : base(line) {
      this.values = values;
    }

      public override List<Statement> process(Registers r, Block block) {    
      return JavaUtil.asList<Statement>(new Return(values) { line = this.line });
    }
  
  }
}
