// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class HeadersTests
{
    private static readonly Options s_headers = new() { MetadataDisassemblers = [new HeadersDisassembler()] };

    private static TestImage OneMethod()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        image.AddMethod("M", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), il => il.OpCode(ILOpCode.Ret));
        return image;
    }

    [Fact]
    public void Pe32() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // ----- DOS Header:
        // Magic:                      0x5a4d
        // Bytes on last page:         0x0090
        // Pages in file:              0x0003
        // Relocations:                0x0000
        // Size of header (paragraphs):0x0004
        // Min extra paragraphs:       0x0000
        // Max extra paragraphs:       0xffff
        // Initial (relative) SS:      0x0000
        // Initial SP:                 0x00b8
        // Checksum:                   0x0000
        // Initial IP:                 0x0000
        // Initial (relative) CS:      0x0000
        // File addr. of reloc table:  0x0040
        // Overlay number:             0x0000
        // OEM identifier:             0x0000
        // OEM info:                   0x0000
        // File addr. of COFF header:  0x0080
        // ----- COFF/PE Headers:
        // Signature:                  0x00004550
        // ----- COFF Header:
        // Machine:                    0x014c
        // Number of sections:         0x0002
        // Time-date stamp:            0x12345678
        // Ptr to symbol table:        0x00000000
        // Number of symbols:          0x00000000
        // Size of optional header:    0x00e0
        // Characteristics:            0x2002
        // ----- PE Optional Header (32 bit):
        // Magic:                          0x010b
        // Major linker version:           0x30
        // Minor linker version:           0x00
        // Size of code:                   0x00000400
        // Size of init.data:              0x00000200
        // Size of uninit.data:            0x00000000
        // Addr. of entry point:           0x000022a6
        // Base of code:                   0x00002000
        // Base of data:                   0x00004000
        // Image base:                     0x00400000
        // Section alignment:              0x00002000
        // File alignment:                 0x00000200
        // Major OS version:               0x0004
        // Minor OS version:               0x0000
        // Major image version:            0x0000
        // Minor image version:            0x0000
        // Major subsystem version:        0x0004
        // Minor subsystem version:        0x0000
        // Size of image:                  0x00006000
        // Size of headers:                0x00000200
        // Checksum:                       0x00000000
        // Subsystem:                      0x0003
        // DLL characteristics:            0x8540
        // Size of stack reserve:          0x00100000
        // Size of stack commit:           0x00001000
        // Size of heap reserve:           0x00100000
        // Size of heap commit:            0x00001000
        // Directories:                    0x00000010
        // 0x00000000 [0x00000000] address [size] of Export Directory:          
        // 0x00002254 [0x0000004f] address [size] of Import Directory:          
        // 0x00000000 [0x00000000] address [size] of Resource Directory:        
        // 0x00000000 [0x00000000] address [size] of Exception Directory:       
        // 0x00000000 [0x00000000] address [size] of Security Directory:        
        // 0x00004000 [0x0000000c] address [size] of Base Relocation Table:     
        // 0x00002238 [0x0000001c] address [size] of Debug Directory:           
        // 0x00000000 [0x00000000] address [size] of Architecture Specific:     
        // 0x00000000 [0x00000000] address [size] of Global Pointer:            
        // 0x00000000 [0x00000000] address [size] of TLS Directory:             
        // 0x00000000 [0x00000000] address [size] of Load Config Directory:     
        // 0x00000000 [0x00000000] address [size] of Bound Import Directory:    
        // 0x00002000 [0x00000008] address [size] of Import Address Table:      
        // 0x00000000 [0x00000000] address [size] of Delay Load IAT:            
        // 0x00002008 [0x00000048] address [size] of CLR Header:                


        // Image sections:
        //              .text
        //              0x000002ac Virtual Size
        //              0x00002000 Virtual Address
        //              0x00000400 Size of Raw Data
        //              0x00000200 Pointer to Raw Data
        //              0x00000000 Pointer to Relocations
        //              0x00000000 Pointer to Linenumbers
        //                  0x0000 Number of Relocations
        //                  0x0000 Number of Linenumbers
        //              0x60000020 Characteristics
        //                         CNT_CODE
        //                         MEM_EXECUTE
        //                         MEM_READ

        //              .reloc
        //              0x0000000c Virtual Size
        //              0x00004000 Virtual Address
        //              0x00000200 Size of Raw Data
        //              0x00000600 Pointer to Raw Data
        //              0x00000000 Pointer to Relocations
        //              0x00000000 Pointer to Linenumbers
        //                  0x0000 Number of Relocations
        //                  0x0000 Number of Linenumbers
        //              0x42000040 Characteristics
        //                         CNT_INITIALIZED_DATA
        //                         MEM_DISCARDABLE
        //                         MEM_READ

        // Base Relocation Table
        //              0x00002000 Page RVA
        //              0x0000000c Block Size
        //              0x00000002 Number of Entries
        //              Entry 1: Type 0x3 Offset 0x000002a8
        //              Entry 2: Type 0x0 Offset 0x00000000

        // Import Address Table
        //     DLL : mscoree.dll
        //              0x00002000 Import Address Table
        //              0x00002296 Import Name Table
        //              0          Time Date Stamp
        //              0          Index of First Forwarder Reference
        //
        //              0x0000  _CorDllMain

        // Delay Load Import Address Table
        // No data.

        // Entry point code:
        //FF 25 00 20 40 00 


        // ----- CLR Header:
        // Header size:                        0x00000048
        // Major runtime version:              0x0002
        // Minor runtime version:              0x0005
        // 0x00002054 [0x00000164] address [size] of Metadata Directory:        
        // Flags:                              0x00000001
        // Entry point token:                  0x00000000
        // 0x00000000 [0x00000000] address [size] of Resources Directory:       
        // 0x000021b8 [0x00000080] address [size] of Strong Name Signature:     
        // 0x00000000 [0x00000000] address [size] of CodeManager Table:         
        // 0x00000000 [0x00000000] address [size] of VTableFixups Directory:    
        // 0x00000000 [0x00000000] address [size] of Export Address Table:      
        // 0x00000000 [0x00000000] address [size] of Precompile Header:         

        // Metadata Header
        //    Storage Signature:
        //              0x424a5342 Signature
        //                  0x0001 Major Version
        //                  0x0001 Minor Version
        //              0x00000000 Extra Data Offset
        //              0x0000000c Version String Length
        //              'v4.0.30319' Version String
        //    Storage Header:
        //                    0x00 Flags
        //                  0x0005 Number of Streams
        //    Stream 1:
        //              0x0000006c Offset
        //              0x00000098 Size
        //              '#~' Name
        //    Stream 2:
        //              0x00000104 Offset
        //              0x0000003c Size
        //              '#Strings' Name
        //    Stream 3:
        //              0x00000140 Offset
        //              0x00000004 Size
        //              '#US' Name
        //    Stream 4:
        //              0x00000144 Offset
        //              0x00000010 Size
        //              '#GUID' Name
        //    Stream 5:
        //              0x00000154 Offset
        //              0x00000010 Size
        //              '#Blob' Name

        //    Metadata Stream Header:
        //              0x00000000 Reserved
        //                    0x02 Major
        //                    0x00 Minor
        //                    0x00 Heaps
        //                    0x01 Rid
        //      0x0000000900000047 MaskValid
        //      0x000016003301fa00 Sorted

        // Code Manager Table:
        //  default


        // Export Address Table Jumps:
        // No data.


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

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .method public static void  M() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, OneMethod().Build(
        header: new PEHeaderBuilder(machine: Machine.I386, imageCharacteristics: Characteristics.ExecutableImage | Characteristics.Dll)), s_headers);

    [Fact]
    public void Pe64() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // ----- DOS Header:
        // Magic:                      0x5a4d
        // Bytes on last page:         0x0090
        // Pages in file:              0x0003
        // Relocations:                0x0000
        // Size of header (paragraphs):0x0004
        // Min extra paragraphs:       0x0000
        // Max extra paragraphs:       0xffff
        // Initial (relative) SS:      0x0000
        // Initial SP:                 0x00b8
        // Checksum:                   0x0000
        // Initial IP:                 0x0000
        // Initial (relative) CS:      0x0000
        // File addr. of reloc table:  0x0040
        // Overlay number:             0x0000
        // OEM identifier:             0x0000
        // OEM info:                   0x0000
        // File addr. of COFF header:  0x0080
        // ----- COFF/PE Headers:
        // Signature:                  0x00004550
        // ----- COFF Header:
        // Machine:                    0x8664
        // Number of sections:         0x0001
        // Time-date stamp:            0x12345678
        // Ptr to symbol table:        0x00000000
        // Number of symbols:          0x00000000
        // Size of optional header:    0x00f0
        // Characteristics:            0x0022
        // ----- PE Optional Header (64 bit):
        // Magic:                          0x020b
        // Major linker version:           0x30
        // Minor linker version:           0x00
        // Size of code:                   0x00000400
        // Size of init.data:              0x00000000
        // Size of uninit.data:            0x00000000
        // Addr. of entry point:           0x00000000
        // Base of code:                   0x00002000
        // Image base:                     0x0000000000400000
        // Section alignment:              0x00002000
        // File alignment:                 0x00000200
        // Major OS version:               0x0004
        // Minor OS version:               0x0000
        // Major image version:            0x0000
        // Minor image version:            0x0000
        // Major subsystem version:        0x0004
        // Minor subsystem version:        0x0000
        // Size of image:                  0x00004000
        // Size of headers:                0x00000200
        // Checksum:                       0x00000000
        // Subsystem:                      0x0002
        // DLL characteristics:            0x0140
        // Size of stack reserve:          0x0000000000100000
        // Size of stack commit:           0x0000000000001000
        // Size of heap reserve:           0x0000000000100000
        // Size of heap commit:            0x0000000000001000
        // Directories:                    0x00000010
        // 0x00000000 [0x00000000] address [size] of Export Directory:          
        // 0x00000000 [0x00000000] address [size] of Import Directory:          
        // 0x00000000 [0x00000000] address [size] of Resource Directory:        
        // 0x00000000 [0x00000000] address [size] of Exception Directory:       
        // 0x00000000 [0x00000000] address [size] of Security Directory:        
        // 0x00000000 [0x00000000] address [size] of Base Relocation Table:     
        // 0x00002230 [0x0000001c] address [size] of Debug Directory:           
        // 0x00000000 [0x00000000] address [size] of Architecture Specific:     
        // 0x00000000 [0x00000000] address [size] of Global Pointer:            
        // 0x00000000 [0x00000000] address [size] of TLS Directory:             
        // 0x00000000 [0x00000000] address [size] of Load Config Directory:     
        // 0x00000000 [0x00000000] address [size] of Bound Import Directory:    
        // 0x00000000 [0x00000000] address [size] of Import Address Table:      
        // 0x00000000 [0x00000000] address [size] of Delay Load IAT:            
        // 0x00002000 [0x00000048] address [size] of CLR Header:                


        // Image sections:
        //              .text
        //              0x0000024c Virtual Size
        //              0x00002000 Virtual Address
        //              0x00000400 Size of Raw Data
        //              0x00000200 Pointer to Raw Data
        //              0x00000000 Pointer to Relocations
        //              0x00000000 Pointer to Linenumbers
        //                  0x0000 Number of Relocations
        //                  0x0000 Number of Linenumbers
        //              0x60000020 Characteristics
        //                         CNT_CODE
        //                         MEM_EXECUTE
        //                         MEM_READ

        // Base Relocation Table
        // No data.
        // Import Address Table
        // No data.
        // Delay Load Import Address Table
        // No data.


        // ----- CLR Header:
        // Header size:                        0x00000048
        // Major runtime version:              0x0002
        // Minor runtime version:              0x0005
        // 0x0000204c [0x00000164] address [size] of Metadata Directory:        
        // Flags:                              0x00000001
        // Entry point token:                  0x00000000
        // 0x00000000 [0x00000000] address [size] of Resources Directory:       
        // 0x000021b0 [0x00000080] address [size] of Strong Name Signature:     
        // 0x00000000 [0x00000000] address [size] of CodeManager Table:         
        // 0x00000000 [0x00000000] address [size] of VTableFixups Directory:    
        // 0x00000000 [0x00000000] address [size] of Export Address Table:      
        // 0x00000000 [0x00000000] address [size] of Precompile Header:         

        // Metadata Header
        //    Storage Signature:
        //              0x424a5342 Signature
        //                  0x0001 Major Version
        //                  0x0001 Minor Version
        //              0x00000000 Extra Data Offset
        //              0x0000000c Version String Length
        //              'v4.0.30319' Version String
        //    Storage Header:
        //                    0x00 Flags
        //                  0x0005 Number of Streams
        //    Stream 1:
        //              0x0000006c Offset
        //              0x00000098 Size
        //              '#~' Name
        //    Stream 2:
        //              0x00000104 Offset
        //              0x0000003c Size
        //              '#Strings' Name
        //    Stream 3:
        //              0x00000140 Offset
        //              0x00000004 Size
        //              '#US' Name
        //    Stream 4:
        //              0x00000144 Offset
        //              0x00000010 Size
        //              '#GUID' Name
        //    Stream 5:
        //              0x00000154 Offset
        //              0x00000010 Size
        //              '#Blob' Name

        //    Metadata Stream Header:
        //              0x00000000 Reserved
        //                    0x02 Major
        //                    0x00 Minor
        //                    0x00 Heaps
        //                    0x01 Rid
        //      0x0000000900000047 MaskValid
        //      0x000016003301fa00 Sorted

        // Code Manager Table:
        //  default


        // Export Address Table Jumps:
        // No data.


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
        .imagebase 0x0000000000400000
        .file alignment 0x00000200
        .stackreserve 0x0000000000100000
        .subsystem 0x0002       // WINDOWS_GUI
        .corflags 0x00000001    //  ILONLY


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .method public static void  M() cil managed
          {
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::M

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, OneMethod().Build(
        header: new PEHeaderBuilder(machine: Machine.Amd64, imageCharacteristics: Characteristics.ExecutableImage | Characteristics.LargeAddressAware,
            subsystem: Subsystem.WindowsGui, dllCharacteristics: DllCharacteristics.DynamicBase | DllCharacteristics.NxCompatible)), s_headers);

    [Fact]
    public void EntryPointAndStrongNameSignature()
    {
        var image = new TestImage();
        image.AddType("N", "C", TypeAttributes.Public, image.ObjectType);
        MethodDefinitionHandle main = image.AddMethod("Main", MethodAttributes.Public | MethodAttributes.Static, TestImage.VoidMethodSignature(), il => il.OpCode(ILOpCode.Ret));
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ----- DOS Header:
            // Magic:                      0x5a4d
            // Bytes on last page:         0x0090
            // Pages in file:              0x0003
            // Relocations:                0x0000
            // Size of header (paragraphs):0x0004
            // Min extra paragraphs:       0x0000
            // Max extra paragraphs:       0xffff
            // Initial (relative) SS:      0x0000
            // Initial SP:                 0x00b8
            // Checksum:                   0x0000
            // Initial IP:                 0x0000
            // Initial (relative) CS:      0x0000
            // File addr. of reloc table:  0x0040
            // Overlay number:             0x0000
            // OEM identifier:             0x0000
            // OEM info:                   0x0000
            // File addr. of COFF header:  0x0080
            // ----- COFF/PE Headers:
            // Signature:                  0x00004550
            // ----- COFF Header:
            // Machine:                    0x014c
            // Number of sections:         0x0002
            // Time-date stamp:            0x12345678
            // Ptr to symbol table:        0x00000000
            // Number of symbols:          0x00000000
            // Size of optional header:    0x00e0
            // Characteristics:            0x0002
            // ----- PE Optional Header (32 bit):
            // Magic:                          0x010b
            // Major linker version:           0x30
            // Minor linker version:           0x00
            // Size of code:                   0x00000400
            // Size of init.data:              0x00000200
            // Size of uninit.data:            0x00000000
            // Addr. of entry point:           0x000022aa
            // Base of code:                   0x00002000
            // Base of data:                   0x00004000
            // Image base:                     0x00400000
            // Section alignment:              0x00002000
            // File alignment:                 0x00000200
            // Major OS version:               0x0004
            // Minor OS version:               0x0000
            // Major image version:            0x0000
            // Minor image version:            0x0000
            // Major subsystem version:        0x0004
            // Minor subsystem version:        0x0000
            // Size of image:                  0x00006000
            // Size of headers:                0x00000200
            // Checksum:                       0x00000000
            // Subsystem:                      0x0003
            // DLL characteristics:            0x8540
            // Size of stack reserve:          0x00100000
            // Size of stack commit:           0x00001000
            // Size of heap reserve:           0x00100000
            // Size of heap commit:            0x00001000
            // Directories:                    0x00000010
            // 0x00000000 [0x00000000] address [size] of Export Directory:          
            // 0x00002258 [0x0000004f] address [size] of Import Directory:          
            // 0x00000000 [0x00000000] address [size] of Resource Directory:        
            // 0x00000000 [0x00000000] address [size] of Exception Directory:       
            // 0x00000000 [0x00000000] address [size] of Security Directory:        
            // 0x00004000 [0x0000000c] address [size] of Base Relocation Table:     
            // 0x0000223c [0x0000001c] address [size] of Debug Directory:           
            // 0x00000000 [0x00000000] address [size] of Architecture Specific:     
            // 0x00000000 [0x00000000] address [size] of Global Pointer:            
            // 0x00000000 [0x00000000] address [size] of TLS Directory:             
            // 0x00000000 [0x00000000] address [size] of Load Config Directory:     
            // 0x00000000 [0x00000000] address [size] of Bound Import Directory:    
            // 0x00002000 [0x00000008] address [size] of Import Address Table:      
            // 0x00000000 [0x00000000] address [size] of Delay Load IAT:            
            // 0x00002008 [0x00000048] address [size] of CLR Header:                


            // Image sections:
            //              .text
            //              0x000002b0 Virtual Size
            //              0x00002000 Virtual Address
            //              0x00000400 Size of Raw Data
            //              0x00000200 Pointer to Raw Data
            //              0x00000000 Pointer to Relocations
            //              0x00000000 Pointer to Linenumbers
            //                  0x0000 Number of Relocations
            //                  0x0000 Number of Linenumbers
            //              0x60000020 Characteristics
            //                         CNT_CODE
            //                         MEM_EXECUTE
            //                         MEM_READ

            //              .reloc
            //              0x0000000c Virtual Size
            //              0x00004000 Virtual Address
            //              0x00000200 Size of Raw Data
            //              0x00000600 Pointer to Raw Data
            //              0x00000000 Pointer to Relocations
            //              0x00000000 Pointer to Linenumbers
            //                  0x0000 Number of Relocations
            //                  0x0000 Number of Linenumbers
            //              0x42000040 Characteristics
            //                         CNT_INITIALIZED_DATA
            //                         MEM_DISCARDABLE
            //                         MEM_READ

            // Base Relocation Table
            //              0x00002000 Page RVA
            //              0x0000000c Block Size
            //              0x00000002 Number of Entries
            //              Entry 1: Type 0x3 Offset 0x000002ac
            //              Entry 2: Type 0x0 Offset 0x00000000

            // Import Address Table
            //     DLL : mscoree.dll
            //              0x00002000 Import Address Table
            //              0x0000229a Import Name Table
            //              0          Time Date Stamp
            //              0          Index of First Forwarder Reference
            //
            //              0x0000  _CorExeMain

            // Delay Load Import Address Table
            // No data.

            // Entry point code:
            //FF 25 00 20 40 00 


            // ----- CLR Header:
            // Header size:                        0x00000048
            // Major runtime version:              0x0002
            // Minor runtime version:              0x0005
            // 0x00002054 [0x00000168] address [size] of Metadata Directory:        
            // Flags:                              0x00000009
            // Entry point token:                  0x06000001
            // 0x00000000 [0x00000000] address [size] of Resources Directory:       
            // 0x000021bc [0x00000080] address [size] of Strong Name Signature:     
            // 0x00000000 [0x00000000] address [size] of CodeManager Table:         
            // 0x00000000 [0x00000000] address [size] of VTableFixups Directory:    
            // 0x00000000 [0x00000000] address [size] of Export Address Table:      
            // 0x00000000 [0x00000000] address [size] of Precompile Header:         

            // Metadata Header
            //    Storage Signature:
            //              0x424a5342 Signature
            //                  0x0001 Major Version
            //                  0x0001 Minor Version
            //              0x00000000 Extra Data Offset
            //              0x0000000c Version String Length
            //              'v4.0.30319' Version String
            //    Storage Header:
            //                    0x00 Flags
            //                  0x0005 Number of Streams
            //    Stream 1:
            //              0x0000006c Offset
            //              0x00000098 Size
            //              '#~' Name
            //    Stream 2:
            //              0x00000104 Offset
            //              0x00000040 Size
            //              '#Strings' Name
            //    Stream 3:
            //              0x00000144 Offset
            //              0x00000004 Size
            //              '#US' Name
            //    Stream 4:
            //              0x00000148 Offset
            //              0x00000010 Size
            //              '#GUID' Name
            //    Stream 5:
            //              0x00000158 Offset
            //              0x00000010 Size
            //              '#Blob' Name

            //    Metadata Stream Header:
            //              0x00000000 Reserved
            //                    0x02 Major
            //                    0x00 Minor
            //                    0x00 Heaps
            //                    0x01 Rid
            //      0x0000000900000047 MaskValid
            //      0x000016003301fa00 Sorted

            // Code Manager Table:
            //  default


            // Export Address Table Jumps:
            // No data.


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
            .corflags 0x00000009    //  ILONLY


            // =============== CLASS MEMBERS DECLARATION ===================

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .method public static void  Main() cil managed
              {
                .entrypoint
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::Main

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, image.Build(main, CorFlags.ILOnly | CorFlags.StrongNameSigned,
            new PEHeaderBuilder(machine: Machine.I386, imageCharacteristics: Characteristics.ExecutableImage)), s_headers);
    }

    [Fact]
    public void DebugDirectory()
    {
        var debug = new DebugDirectoryBuilder();
        debug.AddCodeViewEntry("test.pdb", new BlobContentId(new Guid("01234567-89ab-cdef-0123-456789abcdef"), 0x12345678), portablePdbVersion: 0x0100);
        debug.AddReproducibleEntry();
        Disassembly.Verify("""

            //  .NET IL Disassembler.  Version {VERSION}


            // ----- DOS Header:
            // Magic:                      0x5a4d
            // Bytes on last page:         0x0090
            // Pages in file:              0x0003
            // Relocations:                0x0000
            // Size of header (paragraphs):0x0004
            // Min extra paragraphs:       0x0000
            // Max extra paragraphs:       0xffff
            // Initial (relative) SS:      0x0000
            // Initial SP:                 0x00b8
            // Checksum:                   0x0000
            // Initial IP:                 0x0000
            // Initial (relative) CS:      0x0000
            // File addr. of reloc table:  0x0040
            // Overlay number:             0x0000
            // OEM identifier:             0x0000
            // OEM info:                   0x0000
            // File addr. of COFF header:  0x0080
            // ----- COFF/PE Headers:
            // Signature:                  0x00004550
            // ----- COFF Header:
            // Machine:                    0x014c
            // Number of sections:         0x0002
            // Time-date stamp:            0x12345678
            // Ptr to symbol table:        0x00000000
            // Number of symbols:          0x00000000
            // Size of optional header:    0x00e0
            // Characteristics:            0x2002
            // ----- PE Optional Header (32 bit):
            // Magic:                          0x010b
            // Major linker version:           0x30
            // Minor linker version:           0x00
            // Size of code:                   0x00000400
            // Size of init.data:              0x00000200
            // Size of uninit.data:            0x00000000
            // Addr. of entry point:           0x000022e6
            // Base of code:                   0x00002000
            // Base of data:                   0x00004000
            // Image base:                     0x00400000
            // Section alignment:              0x00002000
            // File alignment:                 0x00000200
            // Major OS version:               0x0004
            // Minor OS version:               0x0000
            // Major image version:            0x0000
            // Minor image version:            0x0000
            // Major subsystem version:        0x0004
            // Minor subsystem version:        0x0000
            // Size of image:                  0x00006000
            // Size of headers:                0x00000200
            // Checksum:                       0x00000000
            // Subsystem:                      0x0003
            // DLL characteristics:            0x8540
            // Size of stack reserve:          0x00100000
            // Size of stack commit:           0x00001000
            // Size of heap reserve:           0x00100000
            // Size of heap commit:            0x00001000
            // Directories:                    0x00000010
            // 0x00000000 [0x00000000] address [size] of Export Directory:          
            // 0x00002291 [0x0000004f] address [size] of Import Directory:          
            // 0x00000000 [0x00000000] address [size] of Resource Directory:        
            // 0x00000000 [0x00000000] address [size] of Exception Directory:       
            // 0x00000000 [0x00000000] address [size] of Security Directory:        
            // 0x00004000 [0x0000000c] address [size] of Base Relocation Table:     
            // 0x00002238 [0x00000038] address [size] of Debug Directory:           
            // 0x00000000 [0x00000000] address [size] of Architecture Specific:     
            // 0x00000000 [0x00000000] address [size] of Global Pointer:            
            // 0x00000000 [0x00000000] address [size] of TLS Directory:             
            // 0x00000000 [0x00000000] address [size] of Load Config Directory:     
            // 0x00000000 [0x00000000] address [size] of Bound Import Directory:    
            // 0x00002000 [0x00000008] address [size] of Import Address Table:      
            // 0x00000000 [0x00000000] address [size] of Delay Load IAT:            
            // 0x00002008 [0x00000048] address [size] of CLR Header:                


            // Image sections:
            //              .text
            //              0x000002ec Virtual Size
            //              0x00002000 Virtual Address
            //              0x00000400 Size of Raw Data
            //              0x00000200 Pointer to Raw Data
            //              0x00000000 Pointer to Relocations
            //              0x00000000 Pointer to Linenumbers
            //                  0x0000 Number of Relocations
            //                  0x0000 Number of Linenumbers
            //              0x60000020 Characteristics
            //                         CNT_CODE
            //                         MEM_EXECUTE
            //                         MEM_READ

            //              .reloc
            //              0x0000000c Virtual Size
            //              0x00004000 Virtual Address
            //              0x00000200 Size of Raw Data
            //              0x00000600 Pointer to Raw Data
            //              0x00000000 Pointer to Relocations
            //              0x00000000 Pointer to Linenumbers
            //                  0x0000 Number of Relocations
            //                  0x0000 Number of Linenumbers
            //              0x42000040 Characteristics
            //                         CNT_INITIALIZED_DATA
            //                         MEM_DISCARDABLE
            //                         MEM_READ

            // Base Relocation Table
            //              0x00002000 Page RVA
            //              0x0000000c Block Size
            //              0x00000002 Number of Entries
            //              Entry 1: Type 0x3 Offset 0x000002e8
            //              Entry 2: Type 0x0 Offset 0x00000000

            // Import Address Table
            //     DLL : mscoree.dll
            //              0x00002000 Import Address Table
            //              0x000022d3 Import Name Table
            //              0          Time Date Stamp
            //              0          Index of First Forwarder Reference
            //
            //              0x0000  _CorDllMain

            // Delay Load Import Address Table
            // No data.

            // Entry point code:
            //FF 25 00 20 40 00 


            // ----- CLR Header:
            // Header size:                        0x00000048
            // Major runtime version:              0x0002
            // Minor runtime version:              0x0005
            // 0x00002054 [0x00000164] address [size] of Metadata Directory:        
            // Flags:                              0x00000001
            // Entry point token:                  0x00000000
            // 0x00000000 [0x00000000] address [size] of Resources Directory:       
            // 0x000021b8 [0x00000080] address [size] of Strong Name Signature:     
            // 0x00000000 [0x00000000] address [size] of CodeManager Table:         
            // 0x00000000 [0x00000000] address [size] of VTableFixups Directory:    
            // 0x00000000 [0x00000000] address [size] of Export Address Table:      
            // 0x00000000 [0x00000000] address [size] of Precompile Header:         

            // Metadata Header
            //    Storage Signature:
            //              0x424a5342 Signature
            //                  0x0001 Major Version
            //                  0x0001 Minor Version
            //              0x00000000 Extra Data Offset
            //              0x0000000c Version String Length
            //              'v4.0.30319' Version String
            //    Storage Header:
            //                    0x00 Flags
            //                  0x0005 Number of Streams
            //    Stream 1:
            //              0x0000006c Offset
            //              0x00000098 Size
            //              '#~' Name
            //    Stream 2:
            //              0x00000104 Offset
            //              0x0000003c Size
            //              '#Strings' Name
            //    Stream 3:
            //              0x00000140 Offset
            //              0x00000004 Size
            //              '#US' Name
            //    Stream 4:
            //              0x00000144 Offset
            //              0x00000010 Size
            //              '#GUID' Name
            //    Stream 5:
            //              0x00000154 Offset
            //              0x00000010 Size
            //              '#Blob' Name

            //    Metadata Stream Header:
            //              0x00000000 Reserved
            //                    0x02 Major
            //                    0x00 Minor
            //                    0x00 Heaps
            //                    0x01 Rid
            //      0x0000000900000047 MaskValid
            //      0x000016003301fa00 Sorted

            // Code Manager Table:
            //  default


            // Export Address Table Jumps:
            // No data.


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

            .class public auto ansi N.C
                   extends [System.Runtime]System.Object
            {
              .method public static void  M() cil managed
              {
                // Code size       1 (0x1)
                .maxstack  8
                IL_0000:  ret
              } // end of method C::M

            } // end of class N.C


            // =============================================================

            // *********** DISASSEMBLY COMPLETE ***********************

            """, OneMethod().Build(debugDirectory: debug), s_headers);
    }

    [Fact]
    public void VTableFixupsAndExports() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // ----- DOS Header:
        // Magic:                      0x5a4d
        // Bytes on last page:         0x0090
        // Pages in file:              0x0003
        // Relocations:                0x0000
        // Size of header (paragraphs):0x0004
        // Min extra paragraphs:       0x0000
        // Max extra paragraphs:       0xffff
        // Initial (relative) SS:      0x0000
        // Initial SP:                 0x00b8
        // Checksum:                   0x0000
        // Initial IP:                 0x0000
        // Initial (relative) CS:      0x0000
        // File addr. of reloc table:  0x0040
        // Overlay number:             0x0000
        // OEM identifier:             0x0000
        // OEM info:                   0x0000
        // File addr. of COFF header:  0x0080
        // ----- COFF/PE Headers:
        // Signature:                  0x00004550
        // ----- COFF Header:
        // Machine:                    0x8664
        // Number of sections:         0x0002
        // Time-date stamp:            0x12345678
        // Ptr to symbol table:        0x00000000
        // Number of symbols:          0x00000000
        // Size of optional header:    0x00f0
        // Characteristics:            0x2002
        // ----- PE Optional Header (64 bit):
        // Magic:                          0x020b
        // Major linker version:           0x30
        // Minor linker version:           0x00
        // Size of code:                   0x00000400
        // Size of init.data:              0x00000200
        // Size of uninit.data:            0x00000000
        // Addr. of entry point:           0x00000000
        // Base of code:                   0x00002000
        // Image base:                     0x0000000000400000
        // Section alignment:              0x00002000
        // File alignment:                 0x00000200
        // Major OS version:               0x0004
        // Minor OS version:               0x0000
        // Major image version:            0x0000
        // Minor image version:            0x0000
        // Major subsystem version:        0x0004
        // Minor subsystem version:        0x0000
        // Size of image:                  0x00006000
        // Size of headers:                0x00000200
        // Checksum:                       0x00000000
        // Subsystem:                      0x0003
        // DLL characteristics:            0x8540
        // Size of stack reserve:          0x0000000000100000
        // Size of stack commit:           0x0000000000001000
        // Size of heap reserve:           0x0000000000100000
        // Size of heap commit:            0x0000000000001000
        // Directories:                    0x00000010
        // 0x00004040 [0x00000028] address [size] of Export Directory:          
        // 0x00000000 [0x00000000] address [size] of Import Directory:          
        // 0x00004000 [0x000000e0] address [size] of Resource Directory:        
        // 0x00000000 [0x00000000] address [size] of Exception Directory:       
        // 0x00000000 [0x00000000] address [size] of Security Directory:        
        // 0x00000000 [0x00000000] address [size] of Base Relocation Table:     
        // 0x00002248 [0x0000001c] address [size] of Debug Directory:           
        // 0x00000000 [0x00000000] address [size] of Architecture Specific:     
        // 0x00000000 [0x00000000] address [size] of Global Pointer:            
        // 0x00000000 [0x00000000] address [size] of TLS Directory:             
        // 0x00000000 [0x00000000] address [size] of Load Config Directory:     
        // 0x00000000 [0x00000000] address [size] of Bound Import Directory:    
        // 0x00000000 [0x00000000] address [size] of Import Address Table:      
        // 0x00000000 [0x00000000] address [size] of Delay Load IAT:            
        // 0x00002000 [0x00000048] address [size] of CLR Header:                


        // Image sections:
        //              .text
        //              0x00000264 Virtual Size
        //              0x00002000 Virtual Address
        //              0x00000400 Size of Raw Data
        //              0x00000200 Pointer to Raw Data
        //              0x00000000 Pointer to Relocations
        //              0x00000000 Pointer to Linenumbers
        //                  0x0000 Number of Relocations
        //                  0x0000 Number of Linenumbers
        //              0x60000020 Characteristics
        //                         CNT_CODE
        //                         MEM_EXECUTE
        //                         MEM_READ

        //              .rsrc
        //              0x000000e0 Virtual Size
        //              0x00004000 Virtual Address
        //              0x00000200 Size of Raw Data
        //              0x00000600 Pointer to Raw Data
        //              0x00000000 Pointer to Relocations
        //              0x00000000 Pointer to Linenumbers
        //                  0x0000 Number of Relocations
        //                  0x0000 Number of Linenumbers
        //              0x40000040 Characteristics
        //                         CNT_INITIALIZED_DATA
        //                         MEM_READ

        // Base Relocation Table
        // No data.
        // Import Address Table
        // No data.
        // Delay Load Import Address Table
        // No data.


        // ----- CLR Header:
        // Header size:                        0x00000048
        // Major runtime version:              0x0002
        // Minor runtime version:              0x0005
        // 0x0000204c [0x0000017c] address [size] of Metadata Directory:        
        // Flags:                              0x00000001
        // Entry point token:                  0x00000000
        // 0x00000000 [0x00000000] address [size] of Resources Directory:       
        // 0x000021c8 [0x00000080] address [size] of Strong Name Signature:     
        // 0x00000000 [0x00000000] address [size] of CodeManager Table:         
        // 0x00004000 [0x00000008] address [size] of VTableFixups Directory:    
        // 0x00000000 [0x00000000] address [size] of Export Address Table:      
        // 0x00000000 [0x00000000] address [size] of Precompile Header:         

        // Metadata Header
        //    Storage Signature:
        //              0x424a5342 Signature
        //                  0x0001 Major Version
        //                  0x0001 Minor Version
        //              0x00000000 Extra Data Offset
        //              0x0000000c Version String Length
        //              'v4.0.30319' Version String
        //    Storage Header:
        //                    0x00 Flags
        //                  0x0005 Number of Streams
        //    Stream 1:
        //              0x0000006c Offset
        //              0x000000a4 Size
        //              '#~' Name
        //    Stream 2:
        //              0x00000110 Offset
        //              0x00000048 Size
        //              '#Strings' Name
        //    Stream 3:
        //              0x00000158 Offset
        //              0x00000004 Size
        //              '#US' Name
        //    Stream 4:
        //              0x0000015c Offset
        //              0x00000010 Size
        //              '#GUID' Name
        //    Stream 5:
        //              0x0000016c Offset
        //              0x00000010 Size
        //              '#Blob' Name

        //    Metadata Stream Header:
        //              0x00000000 Reserved
        //                    0x02 Major
        //                    0x00 Minor
        //                    0x00 Heaps
        //                    0x01 Rid
        //      0x0000000900000047 MaskValid
        //      0x000016003301fa00 Sorted

        // Code Manager Table:
        //  default

        // VTableFixup Directory:
        //   IMAGE_COR_VTABLEFIXUP[0]:
        //       RVA:               0x00004010
        //       Count:             0x0002
        //       Type:              0x001e
        //         [0x0000]            (0x         6000001)
        //         [0x0001]            (0x         6000002)


        // Export Address Table Jumps:
        // No data.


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
        .imagebase 0x0000000000400000
        .file alignment 0x00000200
        .stackreserve 0x0000000000100000
        .subsystem 0x0003       // WINDOWS_CUI
        .corflags 0x00000001    //  ILONLY
        .vtfixup [2] int64 fromunmanaged callmostderived retainappdomain at D_00004010 // 0000000006000001 0000000006000002


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .method public static void  First() cil managed
          {
            .vtentry 1 : 1
            .export [7] as Exported
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::First

          .method public static void  Second() cil managed
          {
            .vtentry 1 : 2
            .export [8]
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::Second

        } // end of class N.C


        // =============================================================

        .data D_00004010 = bytearray (
                         01 00 00 06 00 00 00 00 02 00 00 06 00 00 00 00) 
        // *********** DISASSEMBLY COMPLETE ***********************

        """, FixupImage.Build(pe64: true), s_headers);

    [Fact]
    public void VTableFixupDirectoryCutShort() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // ----- DOS Header:
        // Magic:                      0x5a4d
        // Bytes on last page:         0x0090
        // Pages in file:              0x0003
        // Relocations:                0x0000
        // Size of header (paragraphs):0x0004
        // Min extra paragraphs:       0x0000
        // Max extra paragraphs:       0xffff
        // Initial (relative) SS:      0x0000
        // Initial SP:                 0x00b8
        // Checksum:                   0x0000
        // Initial IP:                 0x0000
        // Initial (relative) CS:      0x0000
        // File addr. of reloc table:  0x0040
        // Overlay number:             0x0000
        // OEM identifier:             0x0000
        // OEM info:                   0x0000
        // File addr. of COFF header:  0x0080
        // ----- COFF/PE Headers:
        // Signature:                  0x00004550
        // ----- COFF Header:
        // Machine:                    0x014c
        // Number of sections:         0x0003
        // Time-date stamp:            0x12345678
        // Ptr to symbol table:        0x00000000
        // Number of symbols:          0x00000000
        // Size of optional header:    0x00e0
        // Characteristics:            0x2002
        // ----- PE Optional Header (32 bit):
        // Magic:                          0x010b
        // Major linker version:           0x30
        // Minor linker version:           0x00
        // Size of code:                   0x00000400
        // Size of init.data:              0x00000400
        // Size of uninit.data:            0x00000000
        // Addr. of entry point:           0x000022be
        // Base of code:                   0x00002000
        // Base of data:                   0x00004000
        // Image base:                     0x00400000
        // Section alignment:              0x00002000
        // File alignment:                 0x00000200
        // Major OS version:               0x0004
        // Minor OS version:               0x0000
        // Major image version:            0x0000
        // Minor image version:            0x0000
        // Major subsystem version:        0x0004
        // Minor subsystem version:        0x0000
        // Size of image:                  0x00008000
        // Size of headers:                0x00000200
        // Checksum:                       0x00000000
        // Subsystem:                      0x0003
        // DLL characteristics:            0x8540
        // Size of stack reserve:          0x00100000
        // Size of stack commit:           0x00001000
        // Size of heap reserve:           0x00100000
        // Size of heap commit:            0x00001000
        // Directories:                    0x00000010
        // 0x00004040 [0x00000028] address [size] of Export Directory:          
        // 0x0000226c [0x0000004f] address [size] of Import Directory:          
        // 0x00004000 [0x000000e0] address [size] of Resource Directory:        
        // 0x00000000 [0x00000000] address [size] of Exception Directory:       
        // 0x00000000 [0x00000000] address [size] of Security Directory:        
        // 0x00006000 [0x0000000c] address [size] of Base Relocation Table:     
        // 0x00002250 [0x0000001c] address [size] of Debug Directory:           
        // 0x00000000 [0x00000000] address [size] of Architecture Specific:     
        // 0x00000000 [0x00000000] address [size] of Global Pointer:            
        // 0x00000000 [0x00000000] address [size] of TLS Directory:             
        // 0x00000000 [0x00000000] address [size] of Load Config Directory:     
        // 0x00000000 [0x00000000] address [size] of Bound Import Directory:    
        // 0x00002000 [0x00000008] address [size] of Import Address Table:      
        // 0x00000000 [0x00000000] address [size] of Delay Load IAT:            
        // 0x00002008 [0x00000048] address [size] of CLR Header:                


        // Image sections:
        //              .text
        //              0x000002c4 Virtual Size
        //              0x00002000 Virtual Address
        //              0x00000400 Size of Raw Data
        //              0x00000200 Pointer to Raw Data
        //              0x00000000 Pointer to Relocations
        //              0x00000000 Pointer to Linenumbers
        //                  0x0000 Number of Relocations
        //                  0x0000 Number of Linenumbers
        //              0x60000020 Characteristics
        //                         CNT_CODE
        //                         MEM_EXECUTE
        //                         MEM_READ

        //              .rsrc
        //              0x000000e0 Virtual Size
        //              0x00004000 Virtual Address
        //              0x00000200 Size of Raw Data
        //              0x00000600 Pointer to Raw Data
        //              0x00000000 Pointer to Relocations
        //              0x00000000 Pointer to Linenumbers
        //                  0x0000 Number of Relocations
        //                  0x0000 Number of Linenumbers
        //              0x40000040 Characteristics
        //                         CNT_INITIALIZED_DATA
        //                         MEM_READ

        //              .reloc
        //              0x0000000c Virtual Size
        //              0x00006000 Virtual Address
        //              0x00000200 Size of Raw Data
        //              0x00000800 Pointer to Raw Data
        //              0x00000000 Pointer to Relocations
        //              0x00000000 Pointer to Linenumbers
        //                  0x0000 Number of Relocations
        //                  0x0000 Number of Linenumbers
        //              0x42000040 Characteristics
        //                         CNT_INITIALIZED_DATA
        //                         MEM_DISCARDABLE
        //                         MEM_READ

        // Base Relocation Table
        //              0x00002000 Page RVA
        //              0x0000000c Block Size
        //              0x00000002 Number of Entries
        //              Entry 1: Type 0x3 Offset 0x000002c0
        //              Entry 2: Type 0x0 Offset 0x00000000

        // Import Address Table
        //     DLL : mscoree.dll
        //              0x00002000 Import Address Table
        //              0x000022ae Import Name Table
        //              0          Time Date Stamp
        //              0          Index of First Forwarder Reference
        //
        //              0x0000  _CorDllMain

        // Delay Load Import Address Table
        // No data.

        // Entry point code:
        //FF 25 00 20 40 00 


        // ----- CLR Header:
        // Header size:                        0x00000048
        // Major runtime version:              0x0002
        // Minor runtime version:              0x0005
        // 0x00002054 [0x0000017c] address [size] of Metadata Directory:        
        // Flags:                              0x00000003
        // Entry point token:                  0x00000000
        // 0x00000000 [0x00000000] address [size] of Resources Directory:       
        // 0x000021d0 [0x00000080] address [size] of Strong Name Signature:     
        // 0x00000000 [0x00000000] address [size] of CodeManager Table:         
        // 0x000040dc [0x00000008] address [size] of VTableFixups Directory:    
        // 0x00000000 [0x00000000] address [size] of Export Address Table:      
        // 0x00000000 [0x00000000] address [size] of Precompile Header:         

        // Metadata Header
        //    Storage Signature:
        //              0x424a5342 Signature
        //                  0x0001 Major Version
        //                  0x0001 Minor Version
        //              0x00000000 Extra Data Offset
        //              0x0000000c Version String Length
        //              'v4.0.30319' Version String
        //    Storage Header:
        //                    0x00 Flags
        //                  0x0005 Number of Streams
        //    Stream 1:
        //              0x0000006c Offset
        //              0x000000a4 Size
        //              '#~' Name
        //    Stream 2:
        //              0x00000110 Offset
        //              0x00000048 Size
        //              '#Strings' Name
        //    Stream 3:
        //              0x00000158 Offset
        //              0x00000004 Size
        //              '#US' Name
        //    Stream 4:
        //              0x0000015c Offset
        //              0x00000010 Size
        //              '#GUID' Name
        //    Stream 5:
        //              0x0000016c Offset
        //              0x00000010 Size
        //              '#Blob' Name

        //    Metadata Stream Header:
        //              0x00000000 Reserved
        //                    0x02 Major
        //                    0x00 Minor
        //                    0x00 Heaps
        //                    0x01 Rid
        //      0x0000000900000047 MaskValid
        //      0x000016003301fa00 Sorted

        // Code Manager Table:
        //  default

        // VTableFixup Directory:
        // Failed to get vtable fix-up table.


        // Export Address Table Jumps:
        // No data.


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
        .corflags 0x00000003    //  ILONLY 32BITREQUIRED
        .vtfixup [0] at 0x00000000 /* WARNING: rogue pointer! (size 0x00000000) */ // Bogus RVA for entry.


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .method public static void  First() cil managed
          {
            .export [7] as Exported
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::First

          .method public static void  Second() cil managed
          {
            .export [8]
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::Second

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, FixupImage.Build(pe64: false, "short-directory"), s_headers);

    [Fact]
    public void VTableFixupDirectoryOutsideImage() => Disassembly.Verify("""

        //  .NET IL Disassembler.  Version {VERSION}


        // ----- DOS Header:
        // Magic:                      0x5a4d
        // Bytes on last page:         0x0090
        // Pages in file:              0x0003
        // Relocations:                0x0000
        // Size of header (paragraphs):0x0004
        // Min extra paragraphs:       0x0000
        // Max extra paragraphs:       0xffff
        // Initial (relative) SS:      0x0000
        // Initial SP:                 0x00b8
        // Checksum:                   0x0000
        // Initial IP:                 0x0000
        // Initial (relative) CS:      0x0000
        // File addr. of reloc table:  0x0040
        // Overlay number:             0x0000
        // OEM identifier:             0x0000
        // OEM info:                   0x0000
        // File addr. of COFF header:  0x0080
        // ----- COFF/PE Headers:
        // Signature:                  0x00004550
        // ----- COFF Header:
        // Machine:                    0x014c
        // Number of sections:         0x0003
        // Time-date stamp:            0x12345678
        // Ptr to symbol table:        0x00000000
        // Number of symbols:          0x00000000
        // Size of optional header:    0x00e0
        // Characteristics:            0x2002
        // ----- PE Optional Header (32 bit):
        // Magic:                          0x010b
        // Major linker version:           0x30
        // Minor linker version:           0x00
        // Size of code:                   0x00000400
        // Size of init.data:              0x00000400
        // Size of uninit.data:            0x00000000
        // Addr. of entry point:           0x000022be
        // Base of code:                   0x00002000
        // Base of data:                   0x00004000
        // Image base:                     0x00400000
        // Section alignment:              0x00002000
        // File alignment:                 0x00000200
        // Major OS version:               0x0004
        // Minor OS version:               0x0000
        // Major image version:            0x0000
        // Minor image version:            0x0000
        // Major subsystem version:        0x0004
        // Minor subsystem version:        0x0000
        // Size of image:                  0x00008000
        // Size of headers:                0x00000200
        // Checksum:                       0x00000000
        // Subsystem:                      0x0003
        // DLL characteristics:            0x8540
        // Size of stack reserve:          0x00100000
        // Size of stack commit:           0x00001000
        // Size of heap reserve:           0x00100000
        // Size of heap commit:            0x00001000
        // Directories:                    0x00000010
        // 0x00004040 [0x00000028] address [size] of Export Directory:          
        // 0x0000226c [0x0000004f] address [size] of Import Directory:          
        // 0x00004000 [0x000000e0] address [size] of Resource Directory:        
        // 0x00000000 [0x00000000] address [size] of Exception Directory:       
        // 0x00000000 [0x00000000] address [size] of Security Directory:        
        // 0x00006000 [0x0000000c] address [size] of Base Relocation Table:     
        // 0x00002250 [0x0000001c] address [size] of Debug Directory:           
        // 0x00000000 [0x00000000] address [size] of Architecture Specific:     
        // 0x00000000 [0x00000000] address [size] of Global Pointer:            
        // 0x00000000 [0x00000000] address [size] of TLS Directory:             
        // 0x00000000 [0x00000000] address [size] of Load Config Directory:     
        // 0x00000000 [0x00000000] address [size] of Bound Import Directory:    
        // 0x00002000 [0x00000008] address [size] of Import Address Table:      
        // 0x00000000 [0x00000000] address [size] of Delay Load IAT:            
        // 0x00002008 [0x00000048] address [size] of CLR Header:                


        // Image sections:
        //              .text
        //              0x000002c4 Virtual Size
        //              0x00002000 Virtual Address
        //              0x00000400 Size of Raw Data
        //              0x00000200 Pointer to Raw Data
        //              0x00000000 Pointer to Relocations
        //              0x00000000 Pointer to Linenumbers
        //                  0x0000 Number of Relocations
        //                  0x0000 Number of Linenumbers
        //              0x60000020 Characteristics
        //                         CNT_CODE
        //                         MEM_EXECUTE
        //                         MEM_READ

        //              .rsrc
        //              0x000000e0 Virtual Size
        //              0x00004000 Virtual Address
        //              0x00000200 Size of Raw Data
        //              0x00000600 Pointer to Raw Data
        //              0x00000000 Pointer to Relocations
        //              0x00000000 Pointer to Linenumbers
        //                  0x0000 Number of Relocations
        //                  0x0000 Number of Linenumbers
        //              0x40000040 Characteristics
        //                         CNT_INITIALIZED_DATA
        //                         MEM_READ

        //              .reloc
        //              0x0000000c Virtual Size
        //              0x00006000 Virtual Address
        //              0x00000200 Size of Raw Data
        //              0x00000800 Pointer to Raw Data
        //              0x00000000 Pointer to Relocations
        //              0x00000000 Pointer to Linenumbers
        //                  0x0000 Number of Relocations
        //                  0x0000 Number of Linenumbers
        //              0x42000040 Characteristics
        //                         CNT_INITIALIZED_DATA
        //                         MEM_DISCARDABLE
        //                         MEM_READ

        // Base Relocation Table
        //              0x00002000 Page RVA
        //              0x0000000c Block Size
        //              0x00000002 Number of Entries
        //              Entry 1: Type 0x3 Offset 0x000002c0
        //              Entry 2: Type 0x0 Offset 0x00000000

        // Import Address Table
        //     DLL : mscoree.dll
        //              0x00002000 Import Address Table
        //              0x000022ae Import Name Table
        //              0          Time Date Stamp
        //              0          Index of First Forwarder Reference
        //
        //              0x0000  _CorDllMain

        // Delay Load Import Address Table
        // No data.

        // Entry point code:
        //FF 25 00 20 40 00 


        // ----- CLR Header:
        // Header size:                        0x00000048
        // Major runtime version:              0x0002
        // Minor runtime version:              0x0005
        // 0x00002054 [0x0000017c] address [size] of Metadata Directory:        
        // Flags:                              0x00000003
        // Entry point token:                  0x00000000
        // 0x00000000 [0x00000000] address [size] of Resources Directory:       
        // 0x000021d0 [0x00000080] address [size] of Strong Name Signature:     
        // 0x00000000 [0x00000000] address [size] of CodeManager Table:         
        // 0x7ffffff0 [0x00000008] address [size] of VTableFixups Directory:    
        // 0x00000000 [0x00000000] address [size] of Export Address Table:      
        // 0x00000000 [0x00000000] address [size] of Precompile Header:         

        // Metadata Header
        //    Storage Signature:
        //              0x424a5342 Signature
        //                  0x0001 Major Version
        //                  0x0001 Minor Version
        //              0x00000000 Extra Data Offset
        //              0x0000000c Version String Length
        //              'v4.0.30319' Version String
        //    Storage Header:
        //                    0x00 Flags
        //                  0x0005 Number of Streams
        //    Stream 1:
        //              0x0000006c Offset
        //              0x000000a4 Size
        //              '#~' Name
        //    Stream 2:
        //              0x00000110 Offset
        //              0x00000048 Size
        //              '#Strings' Name
        //    Stream 3:
        //              0x00000158 Offset
        //              0x00000004 Size
        //              '#US' Name
        //    Stream 4:
        //              0x0000015c Offset
        //              0x00000010 Size
        //              '#GUID' Name
        //    Stream 5:
        //              0x0000016c Offset
        //              0x00000010 Size
        //              '#Blob' Name

        //    Metadata Stream Header:
        //              0x00000000 Reserved
        //                    0x02 Major
        //                    0x00 Minor
        //                    0x00 Heaps
        //                    0x01 Rid
        //      0x0000000900000047 MaskValid
        //      0x000016003301fa00 Sorted

        // Code Manager Table:
        //  default

        // VTableFixup Directory:
        // Failed to get vtable fix-up table.


        // Export Address Table Jumps:
        // No data.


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
        .corflags 0x00000003    //  ILONLY 32BITREQUIRED


        // =============== CLASS MEMBERS DECLARATION ===================

        .class public auto ansi N.C
               extends [System.Runtime]System.Object
        {
          .method public static void  First() cil managed
          {
            .export [7] as Exported
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::First

          .method public static void  Second() cil managed
          {
            .export [8]
            // Code size       1 (0x1)
            .maxstack  8
            IL_0000:  ret
          } // end of method C::Second

        } // end of class N.C


        // =============================================================

        // *********** DISASSEMBLY COMPLETE ***********************

        """, FixupImage.Build(pe64: false, "rogue-directory"), s_headers);
}
