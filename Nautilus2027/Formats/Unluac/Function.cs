// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class Function {

    private Version version;
    private Constant[] constants;
    private CodeExtract extract;
  
    public Function(LFunction function) {
      version = function.header.version;
      constants = new Constant[function.constants.Length];
      for(int i = 0; i < constants.Length; i++) {
        constants[i] = new Constant(function.constants[i]);
      }
      extract = function.header.extractor;
    }
  
    public virtual bool isConstant(int register) {
      return extract.is_k(register);
    }

    public virtual int constantIndex(int register) {
      return extract.get_k(register);
    }

    public virtual ConstantExpression getGlobalName(int constantIndex) {
      Constant constant = constants[constantIndex];
      if(!constant.isIdentifierPermissive(version)) throw new InvalidOperationException();
      return new ConstantExpression(constant, true, constantIndex);
    }
  
    public virtual ConstantExpression getConstantExpression(int constantIndex) {
      Constant constant = constants[constantIndex];
      return new ConstantExpression(constant, constant.isIdentifier(version), constantIndex);
    }
  
    public virtual GlobalExpression getGlobalExpression(int constantIndex) {
      return new GlobalExpression(getGlobalName(constantIndex), constantIndex);
    }
  
    public virtual Version getVersion() {
      return version;
    }
  
  }
}
