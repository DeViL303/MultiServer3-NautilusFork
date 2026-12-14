// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class Validator {

  	public static void process(Decompiler d) {
  		Code code = d.code;
  		for(int line = 1; line <= code.Length; line++) {
  			switch(code.op(line).id) {
  				case OpId.EQ: {
  				  /* TODO
  					AssertionManager.assertCritical(
  						line + 1 <= code.Length && code.isJMP(line + 1),
  						"ByteCode validation failed; EQ instruction is not followed by JMP"
  					);
  					break;*/
  				  break;   // Java falls through to LT, which only breaks
  				}
  				case OpId.LT: {
  					break;
  				}
  				default:
  				  break;
  			}
  		}
  	}
	
  	//static only
  	private Validator() {}
	
  }
}
