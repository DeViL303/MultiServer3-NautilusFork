// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class Walker {

    public virtual void visitStatement(Statement stmt) {
    
    }
  
    public virtual void visitExpression(Expression expr) {
    
    }
  
  }

  /// <summary>Stands in for the Java anonymous Walker subclasses.</summary>
  public sealed class LambdaWalker : Walker {
    private readonly Action<Statement> onStatement;
    private readonly Action<Expression> onExpression;

    public LambdaWalker(Action<Statement> onStatement, Action<Expression> onExpression) {
      this.onStatement = onStatement;
      this.onExpression = onExpression;
    }

    public override void visitStatement(Statement stmt) { onStatement?.Invoke(stmt); }
    public override void visitExpression(Expression expr) { onExpression?.Invoke(expr); }
  }
}
