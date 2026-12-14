// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  abstract public class Operation {

    public int line;
  
    public Operation(int line) {
      this.line = line;
    }
  
    abstract public List<Statement> process(Registers r, Block block);
  
  }

  /// <summary>Stands in for the Java anonymous Operation subclasses.</summary>
  public sealed class LambdaOperation : Operation {
    private readonly Func<Registers, Block, List<Statement>> body;

    public LambdaOperation(int line, Func<Registers, Block, List<Statement>> body) : base(line) {
      this.body = body;
    }

    public override List<Statement> process(Registers r, Block block) => body(r, block);
  }
}
