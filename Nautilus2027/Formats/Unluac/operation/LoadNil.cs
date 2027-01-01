// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public class LoadNil : Operation {

    public int registerFirst;
    public int registerLast;
  
    public LoadNil(int line, int registerFirst, int registerLast) : base(line) {
      this.registerFirst = registerFirst;
      this.registerLast = registerLast;
    }

      public override List<Statement> process(Registers r, Block block) {
      List<Statement> assignments = new List<Statement>(registerLast - registerFirst + 1);
      Expression nil = ConstantExpression.createNil(line);
      Assignment declare = null;
      int scopeEnd = -1;
      for(int register = registerFirst; register <= registerLast; register++) { UnluacAbort.Check();
        if(r.isAssignable(register, line)) {
          scopeEnd = r.getDeclaration(register, line).end;
        }
      }
      for(int register = registerFirst; register <= registerLast; register++) { UnluacAbort.Check();
        r.setValue(register, line, nil);
        if(r.isAssignable(register, line) && r.getDeclaration(register, line).end == scopeEnd && register >= block.closeRegister) {
          if((r.getDeclaration(register, line).begin == line)) {
            if(declare == null) {
              declare = new Assignment();
              assignments.Add(declare);
            }
            declare.addLast(r.getTarget(register, line), nil, line);
          } else {
            assignments.Add(new Assignment(r.getTarget(register, line), nil, line));
          }
        }
      }
      return assignments;
     }
  
  }
}
