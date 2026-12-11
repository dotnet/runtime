// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef _formatType_h
#define _formatType_h

#include "corpriv.h"					// for IMDInternalImport

void appendStr(CQuickBytes *out, const char* str, unsigned len=(unsigned)-1);
void insertStr(CQuickBytes *out, const char* str);
char* asString(CQuickBytes *out);

const char* PrettyPrintSig(
    PCCOR_SIGNATURE typePtr,            // type to convert,
    unsigned typeLen,					// the length of 'typePtr'
    const char* name,                   // can be "", the name of the method for this sig 0 means local var sig
    CQuickBytes *out,                   // where to put the pretty printed string
    IMDInternalImport *pIMDI);          // ptr to IMDInternalImport class with ComSig

PCCOR_SIGNATURE PrettyPrintType(
    PCCOR_SIGNATURE typePtr,            // type to convert,
    CQuickBytes *out,                   // where to put the pretty printed string
    IMDInternalImport *pIMDI);          // ptr to IMDInternal class with ComSig

PCCOR_SIGNATURE PrettyPrintTypeOrDef(   // simple wrapper of PrettyPrintType
    PCCOR_SIGNATURE typePtr,            // type to convert,
    CQuickBytes *out,                   // where to put the pretty printed string
    IMDInternalImport *pIMDI);          // ptr to IMDInternal class with ComSig

const char* PrettyPrintClass(
    CQuickBytes *out,                   // where to put the pretty printed string
    mdToken tk,					 		// The class token to look up
    IMDInternalImport *pIMDI);          // ptr to IMDInternalImport class with ComSig

#endif
