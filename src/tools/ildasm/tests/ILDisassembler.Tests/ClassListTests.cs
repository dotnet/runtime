// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class ClassListTests
{
    private static readonly Options s_classList = new() { MetadataDisassemblers = [new ClassListDisassembler()] };

    [Fact]
    public void NoClasses() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // No classes defined in this module

        // Metadata version: v4.0.30319
        .assembly test
        {
          .hash algorithm 0x00008004
          .ver 0:0:0:0
        }
        .module test.dll
        // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
        .imagebase 0x00400000
        .file alignment 0x00000200
        .stackreserve 0x00100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000001    //  ILONLY

        // *********** DISASSEMBLY COMPLETE ***********************

        """, new TestImage().Build(), s_classList);

    [Fact]
    public void Visibilities()
    {
        var image = new TestImage();
        TypeDefinitionHandle outer = image.AddType("N", "Public", TypeAttributes.Public, image.ObjectType);
        image.AddType("N", "Private", TypeAttributes.NotPublic, image.ObjectType);
        (string Name, TypeAttributes Visibility)[] nested =
        [
            ("NestedPublic", TypeAttributes.NestedPublic),
            ("NestedPrivate", TypeAttributes.NestedPrivate),
            ("NestedFamily", TypeAttributes.NestedFamily),
            ("NestedAssembly", TypeAttributes.NestedAssembly),
            ("NestedFamANDAssem", TypeAttributes.NestedFamANDAssem),
            ("NestedFamORAssem", TypeAttributes.NestedFamORAssem),
        ];
        foreach ((string name, TypeAttributes visibility) in nested)
        {
            image.Metadata.AddNestedType(image.AddType("", name, visibility, image.ObjectType), outer);
        }

        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // Classes defined in this module:
            //~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~
            // Class Public                         (public) (auto) (ansi) 
            // Class Private                        (auto) (ansi) 
            // Class NestedPublic                   (auto) (ansi) (nested public) 
            // Class NestedPrivate                  (auto) (ansi) (nested private) 
            // Class NestedFamily                   (auto) (ansi) (nested family) 
            // Class NestedAssembly                 (auto) (ansi) (nested assembly) 
            // Class NestedFamANDAssem              (auto) (ansi) (nested famANDassem) 
            // Class NestedFamORAssem               (auto) (ansi) (nested famORassem) 
            //~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~


            // Metadata version: v4.0.30319
            .assembly extern System.Runtime
            {
              .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
              .ver 10:0:0:0
            }
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .module test.dll
            // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            .imagebase 0x00400000
            .file alignment 0x00000200
            .stackreserve 0x00100000
            .subsystem 0x0003       // WINDOWS_CUI
            .corflags 0x00000001    //  ILONLY


            // =============== CLASS MEMBERS DECLARATION ===================

            .class public auto ansi N.Public
                   extends [System.Runtime]System.Object
            {
              .class auto ansi nested public NestedPublic
                     extends [System.Runtime]System.Object
              {
              } // end of class NestedPublic

              .class auto ansi nested private NestedPrivate
                     extends [System.Runtime]System.Object
              {
              } // end of class NestedPrivate

              .class auto ansi nested family NestedFamily
                     extends [System.Runtime]System.Object
              {
              } // end of class NestedFamily

              .class auto ansi nested assembly NestedAssembly
                     extends [System.Runtime]System.Object
              {
              } // end of class NestedAssembly

              .class auto ansi nested famandassem NestedFamANDAssem
                     extends [System.Runtime]System.Object
              {
              } // end of class NestedFamANDAssem

              .class auto ansi nested famorassem NestedFamORAssem
                     extends [System.Runtime]System.Object
              {
              } // end of class NestedFamORAssem

            } // end of class N.Public

            .class private auto ansi N.Private
                   extends [System.Runtime]System.Object
            {
            } // end of class N.Private


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), s_classList);
    }

    [Fact]
    public void LayoutsAndStringFormats()
    {
        var image = new TestImage();
        image.AddType("N", "Auto", TypeAttributes.Public | TypeAttributes.AutoLayout | TypeAttributes.AnsiClass, image.ObjectType);
        image.AddType("N", "Sequential", TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.UnicodeClass, image.ValueType);
        image.AddType("N", "Explicit", TypeAttributes.Public | TypeAttributes.ExplicitLayout | TypeAttributes.AutoClass, image.ValueType);
        image.AddType("N", "Extended", TypeAttributes.Public | TypeAttributes.ExtendedLayout, image.ValueType);
        image.AddType("N", "Custom", TypeAttributes.Public | TypeAttributes.CustomFormatClass, image.ObjectType);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // Classes defined in this module:
            //~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~
            // Class Auto                           (public) (auto) (ansi) 
            // Class Sequential                     (public) (sequential) (unicode) 
            // Class Explicit                       (public) (explicit) (autochar) 
            // Class Extended                       (public) (extended) (ansi) 
            // Class Custom                         (public) (auto) 
            //~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~


            // Metadata version: v4.0.30319
            .assembly extern System.Runtime
            {
              .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
              .ver 10:0:0:0
            }
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .module test.dll
            // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            .imagebase 0x00400000
            .file alignment 0x00000200
            .stackreserve 0x00100000
            .subsystem 0x0003       // WINDOWS_CUI
            .corflags 0x00000001    //  ILONLY


            // =============== CLASS MEMBERS DECLARATION ===================

            .class public auto ansi N.Auto
                   extends [System.Runtime]System.Object
            {
            } // end of class N.Auto

            .class public sequential unicode N.Sequential
                   extends [System.Runtime]System.ValueType
            {
            } // end of class N.Sequential

            .class public explicit autochar N.Explicit
                   extends [System.Runtime]System.ValueType
            {
            } // end of class N.Explicit

            .class public extended ansi N.Extended
                   extends [System.Runtime]System.ValueType
            {
            } // end of class N.Extended

            .class public auto N.Custom
                   extends [System.Runtime]System.Object
            {
            } // end of class N.Custom


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), s_classList);
    }

    [Fact]
    public void OtherFlags()
    {
        var image = new TestImage();
        image.AddType("N", "Abstract", TypeAttributes.Public | TypeAttributes.Abstract, image.ObjectType);
        image.AddType("N", "Sealed", TypeAttributes.Public | TypeAttributes.Sealed, image.ObjectType);
        image.AddType("N", "Import", TypeAttributes.Public | TypeAttributes.Import, image.ObjectType);
        image.AddType("N", "WindowsRuntime", TypeAttributes.Public | TypeAttributes.WindowsRuntime, image.ObjectType);
        image.AddType("N", "I", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // Classes defined in this module:
            //~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~
            // Class Abstract                       (public) (abstract) (auto) (ansi) 
            // Class Sealed                         (public) (auto) (ansi) (sealed) 
            // Class Import                         (public) (auto) (ansi) (import) 
            // Class WindowsRuntime                 (public) (auto) (ansi) (windowsruntime) 
            // Interface I                              (public) (abstract) (auto) (ansi) 
            //~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~


            // Metadata version: v4.0.30319
            .assembly extern System.Runtime
            {
              .publickeytoken = (B0 3F 5F 7F 11 D5 0A 3A )                         // .?_....:
              .ver 10:0:0:0
            }
            .assembly test
            {
              .hash algorithm 0x00008004
              .ver 0:0:0:0
            }
            .module test.dll
            // MVID: {a1b2c3d4-e5f6-4789-abcd-ef0123456789}
            .imagebase 0x00400000
            .file alignment 0x00000200
            .stackreserve 0x00100000
            .subsystem 0x0003       // WINDOWS_CUI
            .corflags 0x00000001    //  ILONLY


            // =============== CLASS MEMBERS DECLARATION ===================

            .class public abstract auto ansi N.Abstract
                   extends [System.Runtime]System.Object
            {
            } // end of class N.Abstract

            .class public auto ansi sealed N.Sealed
                   extends [System.Runtime]System.Object
            {
            } // end of class N.Sealed

            .class public auto ansi import N.Import
                   extends [System.Runtime]System.Object
            {
            } // end of class N.Import

            .class public auto ansi windowsruntime N.WindowsRuntime
                   extends [System.Runtime]System.Object
            {
            } // end of class N.WindowsRuntime

            .class interface public abstract auto ansi N.I
            {
            } // end of class N.I


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(), s_classList);
    }
}
