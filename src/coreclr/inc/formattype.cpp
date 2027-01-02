// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//

//
/******************************************************************************/
/*                                 formatType.cpp                             */
/******************************************************************************/
#include "formattype.h"

/******************************************************************************/
char* asString(CQuickBytes *out) {
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
    }
    CONTRACTL_END;

    SIZE_T oldSize = out->Size();
    out->ReSizeThrows(oldSize + 1);
    char* cur = &((char*) out->Ptr())[oldSize];
    *cur = 0;
    out->ReSizeThrows(oldSize);     // Don't count the null character
    return((char*) out->Ptr());
}

void appendStr(CQuickBytes *out, const char* str, unsigned len) {
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
    }
    CONTRACTL_END;

    if(len == (unsigned)(-1)) len = (unsigned)strlen(str);
    SIZE_T oldSize = out->Size();
    out->ReSizeThrows(oldSize + len);
    char* cur = &((char*) out->Ptr())[oldSize];
    memcpy(cur, str, len);
        // Note no trailing null!
}

void appendChar(CQuickBytes *out, char chr) {
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
    }
    CONTRACTL_END;

    SIZE_T oldSize = out->Size();
    out->ReSizeThrows(oldSize + 1);
    ((char*) out->Ptr())[oldSize] = chr;
        // Note no trailing null!
}

void insertStr(CQuickBytes *out, const char* str) {
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
    }
    CONTRACTL_END;

    unsigned len = (unsigned)strlen(str);
    SIZE_T oldSize = out->Size();
    out->ReSizeThrows(oldSize + len);
    char* cur = &((char*) out->Ptr())[len];
    memmove(cur,out->Ptr(),oldSize);
    memcpy(out->Ptr(), str, len);
        // Note no trailing null!
}

static void appendStrNum(CQuickBytes *out, int num) {
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
    }
    CONTRACTL_END;

    char buff[16];
    sprintf_s(buff, ARRAY_SIZE(buff), "%d", num);
    appendStr(out, buff);
}

PCCOR_SIGNATURE PrettyPrintSignature(
    PCCOR_SIGNATURE typePtr,            // type to convert,
    unsigned typeLen,                   // the length of 'typePtr'
    const char* name,                   // can be "", the name of the method for this sig 0 means local var sig
    CQuickBytes *out,                   // where to put the pretty printed string
    IMDInternalImport *pIMDI);          // ptr to IMDInternalImport class with ComSig


PCCOR_SIGNATURE PrettyPrintTypeOrDef(
    PCCOR_SIGNATURE typePtr,            // type to convert,
    CQuickBytes *out,                   // where to put the pretty printed string
    IMDInternalImport *pIMDI);          // ptr to IMDInternal class with ComSig


/******************************************************************************/
const char* PrettyPrintSig(
    PCCOR_SIGNATURE typePtr,            // type to convert,
    unsigned typeLen,                   // the length of 'typePtr'
    const char* name,                   // can be "", the name of the method for this sig 0 means local var sig
    CQuickBytes *out,                   // where to put the pretty printed string
    IMDInternalImport *pIMDI)           // ptr to IMDInternalImport class with ComSig
{
    STATIC_CONTRACT_THROWS;

    EX_TRY
    {
        PrettyPrintSignature(typePtr,
                             typeLen,
                             name,
                             out,
                             pIMDI);
    }
    EX_CATCH
    {
        out->Shrink(0);
        appendStr(out,"ERROR PARSING THE SIGNATURE");
    }
    EX_END_CATCH

    return(asString(out));
}

/********************************************************************************/
// Converts a com signature to a printable signature.
// Note that return value is pointing at the CQuickBytes buffer,

PCCOR_SIGNATURE PrettyPrintSignature(
    PCCOR_SIGNATURE typePtr,    // type to convert,
    unsigned typeLen,           // the length of 'typePtr'
    const char* name,           // can be "", the name of the method for this sig 0 means local var sig
    CQuickBytes *out,           // where to put the pretty printed string
    IMDInternalImport *pIMDI)   // ptr to IMDInternalImport class with ComSig
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
    }
    CONTRACTL_END;

    unsigned numArgs;
    PCCOR_SIGNATURE typeEnd = typePtr + typeLen;
    const char* openpar = "(";
    const char* closepar = ")";

    // 0 means a local var sig
    if (name != 0)
    {
        // get the calling convention out
        unsigned callConv = CorSigUncompressCallingConv(typePtr);

        // should not be a local var sig
        _ASSERTE(!isCallConv(callConv, IMAGE_CEE_CS_CALLCONV_LOCAL_SIG));

        if (isCallConv(callConv, IMAGE_CEE_CS_CALLCONV_FIELD))
        {
            typePtr = PrettyPrintTypeOrDef(typePtr, out, pIMDI);
            if (*name)
            {
                appendChar(out, ' ');
                appendStr(out, name);
            }
            return(typePtr);
        }

        if (callConv & IMAGE_CEE_CS_CALLCONV_EXPLICITTHIS)
            appendStr(out, "explicit ");

        if (callConv & IMAGE_CEE_CS_CALLCONV_HASTHIS)
            appendStr(out, "instance ");

        if (isCallConv(callConv, IMAGE_CEE_CS_CALLCONV_GENERICINST))
        {
          openpar = "<";
          closepar = ">";
        }
        else
        {
            const char* const callConvUndefined = (const char*)-1;
            static const char* const callConvNames[16] = {
                "",
                "unmanaged cdecl ",
                "unmanaged stdcall ",
                "unmanaged thiscall ",
                "unmanaged fastcall ",
                "vararg ",
                callConvUndefined, // field
                callConvUndefined, // local sig
                callConvUndefined, // property
                "unmanaged ",
                callConvUndefined,
                callConvUndefined,
                callConvUndefined,
                callConvUndefined,
                callConvUndefined,
                callConvUndefined
                };
            static_assert(ARRAY_SIZE(callConvNames) == (IMAGE_CEE_CS_CALLCONV_MASK + 1));

            char tmp[32];
            unsigned callConvIdx = callConv & IMAGE_CEE_CS_CALLCONV_MASK;
            const char* name_cc = callConvNames[callConvIdx];
            if (name_cc == callConvUndefined)
            {
                sprintf_s(tmp, ARRAY_SIZE(tmp), "callconv(%u) ", callConvIdx);
                name_cc = tmp;
            }

            appendStr(out, name_cc);
        }

        if (callConv & IMAGE_CEE_CS_CALLCONV_GENERIC)
        {
          CorSigUncompressData(typePtr); // generic parameter count
        }
        numArgs = CorSigUncompressData(typePtr);
        if (!isCallConv(callConv, IMAGE_CEE_CS_CALLCONV_GENERICINST))
        {
                // do return type
            typePtr = PrettyPrintTypeOrDef(typePtr, out, pIMDI);
            if(*name != 0)
            {
                appendChar(out, ' ');
                appendStr(out, name);
            }
        }
    }
    else
    {
        // get the calling convention out
#ifdef _DEBUG
        unsigned callConv =
#endif
            CorSigUncompressCallingConv(typePtr);
#ifdef _DEBUG
        (void)callConv; //prevent "unused variable" warning from GCC
        // should be a local var sig
        _ASSERTE(callConv == IMAGE_CEE_CS_CALLCONV_LOCAL_SIG);
#endif

        numArgs = CorSigUncompressData(typePtr);
    }

    appendStr(out, openpar);

    bool needComma = false;
    while(typePtr < typeEnd)
    {
        if(name) // printing the arguments
        {
            _ASSERTE(typePtr != NULL);
            if (*typePtr == ELEMENT_TYPE_SENTINEL)
            {
                if (needComma)
                    appendChar(out, ',');
                appendStr(out, "...");
                typePtr++;
            }
            else
            {
                if (numArgs <= 0)
                    break;
                if (needComma)
                    appendChar(out, ',');
                typePtr = PrettyPrintTypeOrDef(typePtr, out, pIMDI);
                --numArgs;
            }
        }
        else // printing local vars
        {
            if (numArgs <= 0)
                break;
            if (needComma)
                appendChar(out, ',');
            typePtr = PrettyPrintTypeOrDef(typePtr, out, pIMDI);
            --numArgs;
        }
        needComma = true;
    }
        // Have we finished printing all the arguments?
    if (numArgs > 0) {
        appendStr(out, " [SIGNATURE ENDED PREMATURELY]");
    }

    appendStr(out, closepar);
    return(typePtr);
}


/******************************************************************************/
// pretty prints 'type' or its 'typedef' to the buffer 'out' returns a pointer to the next type,
// or 0 on a format failure; outside ILDASM -- simple wrapper for PrettyPrintType

PCCOR_SIGNATURE PrettyPrintTypeOrDef(
    PCCOR_SIGNATURE typePtr,            // type to convert,
    CQuickBytes *out,                   // where to put the pretty printed string
    IMDInternalImport *pIMDI)           // ptr to IMDInternal class with ComSig
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
    }
    CONTRACTL_END;

    return PrettyPrintType(typePtr,out,pIMDI);
}

/******************************************************************************/
// pretty prints 'type' to the buffer 'out' returns a pointer to the next type,
// or 0 on a format failure

PCCOR_SIGNATURE PrettyPrintType(
    PCCOR_SIGNATURE typePtr,            // type to convert,
    CQuickBytes *out,                   // where to put the pretty printed string
    IMDInternalImport *pIMDI)           // ptr to IMDInternal class with ComSig
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
    }
    CONTRACTL_END;

    mdToken  tk;
    const char* str;
    int typ;
    CQuickBytes tmp;
    CQuickBytes Appendix;
    BOOL Reiterate;
    int n;

    do {
        Reiterate = FALSE;
        switch(typ = *typePtr++) {
            case ELEMENT_TYPE_VOID          :
                str = "void"; goto APPEND;
            case ELEMENT_TYPE_BOOLEAN       :
                str = "bool"; goto APPEND;
            case ELEMENT_TYPE_CHAR          :
                str = "char"; goto APPEND;
            case ELEMENT_TYPE_I1            :
                str = "int8"; goto APPEND;
            case ELEMENT_TYPE_U1            :
                str = "uint8"; goto APPEND;
            case ELEMENT_TYPE_I2            :
                str = "int16"; goto APPEND;
            case ELEMENT_TYPE_U2            :
                str = "uint16"; goto APPEND;
            case ELEMENT_TYPE_I4            :
                str = "int32"; goto APPEND;
            case ELEMENT_TYPE_U4            :
                str = "uint32"; goto APPEND;
            case ELEMENT_TYPE_I8            :
                str = "int64"; goto APPEND;
            case ELEMENT_TYPE_U8            :
                str = "uint64"; goto APPEND;
            case ELEMENT_TYPE_R4            :
                str = "float32"; goto APPEND;
            case ELEMENT_TYPE_R8            :
                str = "float64"; goto APPEND;
            case ELEMENT_TYPE_U             :
                str = "native uint"; goto APPEND;
            case ELEMENT_TYPE_I             :
                str = "native int"; goto APPEND;
            case ELEMENT_TYPE_OBJECT        :
                str = "object"; goto APPEND;
            case ELEMENT_TYPE_STRING        :
                str = "string"; goto APPEND;
            case ELEMENT_TYPE_TYPEDBYREF        :
                str = "typedref"; goto APPEND;
            APPEND:
                appendStr(out, (char*)str);
                break;

            case ELEMENT_TYPE_VALUETYPE    :
                str = "valuetype ";
                goto DO_CLASS;
            case ELEMENT_TYPE_CLASS         :
                str = "class ";
                goto DO_CLASS;

            DO_CLASS:
                appendStr(out, (char*)str);
                typePtr += CorSigUncompressToken(typePtr, &tk);
                if(IsNilToken(tk))
                {
                    appendStr(out, "[ERROR! NIL TOKEN]");
                }
                else PrettyPrintClass(out, tk, pIMDI);
                break;

            case ELEMENT_TYPE_SZARRAY    :
                insertStr(&Appendix,"[]");
                Reiterate = TRUE;
                break;

            case ELEMENT_TYPE_ARRAY       :
                {
                typePtr = PrettyPrintTypeOrDef(typePtr, out, pIMDI);
                _ASSERTE(typePtr != NULL);
                unsigned rank = CorSigUncompressData(typePtr);
                    // <TODO> what is the syntax for the rank 0 case? </TODO>
                if (rank == 0) {
                    appendStr(out, "[BAD: RANK == 0!]");
                }
                else {
                    _ASSERTE(rank != 0);
                    int* lowerBounds = (int*) _alloca(sizeof(int)*2*rank);
                    int* sizes       = &lowerBounds[rank];
                    memset(lowerBounds, 0, sizeof(int)*2*rank);

                    unsigned numSizes = CorSigUncompressData(typePtr);
                    _ASSERTE(numSizes <= rank);
                    unsigned i;
                    for(i =0; i < numSizes; i++)
                        sizes[i] = CorSigUncompressData(typePtr);

                    unsigned numLowBounds = CorSigUncompressData(typePtr);
                    _ASSERTE(numLowBounds <= rank);
                    for(i = 0; i < numLowBounds; i++)
                        typePtr+=CorSigUncompressSignedInt(typePtr,&lowerBounds[i]);

                    appendChar(out, '[');
                    if (rank == 1 && numSizes == 0 && numLowBounds == 0)
                        appendStr(out, "...");
                    else {
                        for(i = 0; i < rank; i++)
                        {
                            //if (sizes[i] != 0 || lowerBounds[i] != 0)
                            {
                                if (lowerBounds[i] == 0 && i < numSizes)
                                    appendStrNum(out, sizes[i]);
                                else
                                {
                                    if(i < numLowBounds)
                                    {
                                        appendStrNum(out, lowerBounds[i]);
                                        appendStr(out, "...");
                                        if (/*sizes[i] != 0 && */i < numSizes)
                                            appendStrNum(out, lowerBounds[i] + sizes[i] - 1);
                                    }
                                }
                            }
                            if (i < rank-1)
                                appendChar(out, ',');
                        }
                    }
                    appendChar(out, ']');
                }
                } break;

            case ELEMENT_TYPE_VAR        :
                appendChar(out, '!');
                n  = CorSigUncompressData(typePtr);
                appendStrNum(out, n);
                break;

            case ELEMENT_TYPE_MVAR        :
                appendChar(out, '!');
                appendChar(out, '!');
                n  = CorSigUncompressData(typePtr);
                appendStrNum(out, n);
                break;

            case ELEMENT_TYPE_FNPTR :
                appendStr(out, "method ");
                typePtr = PrettyPrintSignature(typePtr, 0x7FFF, "*", out, pIMDI);
                break;

            case ELEMENT_TYPE_GENERICINST :
            {
              typePtr = PrettyPrintTypeOrDef(typePtr, out, pIMDI);
              appendStr(out, "<");
              unsigned numArgs = CorSigUncompressData(typePtr);
              bool needComma = false;
              while(numArgs--)
              {
                  if (needComma)
                      appendChar(out, ',');
                  typePtr = PrettyPrintTypeOrDef(typePtr, out, pIMDI);
                  needComma = true;
              }
              appendStr(out, ">");
              break;
            }

            case ELEMENT_TYPE_INTERNAL :
            {
                // ELEMENT_TYPE_INTERNAL <TypeHandle>
                _ASSERTE(sizeof(TypeHandle) == sizeof(void *));
                TypeHandle typeHandle;
                typePtr += CorSigUncompressPointer(typePtr, (void **)&typeHandle);

                MethodTable *pMT = NULL;
                if (typeHandle.IsTypeDesc())
                {
                    pMT = typeHandle.AsTypeDesc()->GetMethodTable();
                    if (pMT)
                    {
                        PrettyPrintClass(out, pMT->GetCl(), pMT->GetMDImport());

                        // It could be a "native version" of the managed type used in interop
                        if (typeHandle.AsTypeDesc()->IsNativeValueType())
                            appendStr(out, "_NativeValueType");
                    }
                    else
                        appendStr(out, "(null)");
                }
                else
                {
                    pMT = typeHandle.AsMethodTable();
                    if (pMT)
                        PrettyPrintClass(out, pMT->GetCl(), pMT->GetMDImport());
                    else
                        appendStr(out, "(null)");
                }

                const char fmt[] = " /* MT: %p */";
                char sz[Max64BitHexString + ARRAY_SIZE(fmt)];
                sprintf_s(sz, ARRAY_SIZE(sz), fmt, pMT);
                appendStr(out, sz);
                break;
            }
            case ELEMENT_TYPE_CMOD_INTERNAL :
            {
                // ELEMENT_TYPE_CMOD_INTERNAL <required> <TypeHandle>
                bool required = *typePtr++ != 0;
                _ASSERTE(sizeof(TypeHandle) == sizeof(void *));
                TypeHandle typeHandle;
                typePtr += CorSigUncompressPointer(typePtr, (void **)&typeHandle);

                MethodTable *pMT = NULL;
                if (typeHandle.IsTypeDesc())
                {
                    pMT = typeHandle.AsTypeDesc()->GetMethodTable();
                    if (pMT)
                    {
                        PrettyPrintClass(out, pMT->GetCl(), pMT->GetMDImport());

                        // It could be a "native version" of the managed type used in interop
                        if (typeHandle.AsTypeDesc()->IsNativeValueType())
                            appendStr(out, "_NativeValueType");
                    }
                    else
                        appendStr(out, "(null)");
                }
                else
                {
                    pMT = typeHandle.AsMethodTable();
                    if (pMT)
                        PrettyPrintClass(out, pMT->GetCl(), pMT->GetMDImport());
                    else
                        appendStr(out, "(null)");
                }

                const char fmt[] = " mod%s(/* MT: %p */)";
                char sz[Max64BitHexString + ARRAY_SIZE(fmt) + ARRAY_SIZE("req")];
                sprintf_s(sz, ARRAY_SIZE(sz), fmt, required ? "req" : "opt", pMT);
                appendStr(out, sz);
                break;
            }


                // Modifiers or depedent types
            case ELEMENT_TYPE_CMOD_OPT	:
                str = " modopt("; goto ADDCLASSTOCMOD;
            case ELEMENT_TYPE_CMOD_REQD	:
                str = " modreq(";
            ADDCLASSTOCMOD:
                typePtr += CorSigUncompressToken(typePtr, &tk);
                tmp.Shrink(0);
                appendStr(&tmp, (char*)str);
                PrettyPrintClass(&tmp, tk, pIMDI);
                appendChar(&tmp,')');
                str = (const char *) asString(&tmp);
                goto MODIFIER;
            case ELEMENT_TYPE_PINNED :
                str = " pinned"; goto MODIFIER;
            case ELEMENT_TYPE_PTR           :
                str = "*"; goto MODIFIER;
            case ELEMENT_TYPE_BYREF         :
                str = "&"; goto MODIFIER;
            MODIFIER:
                insertStr(&Appendix, str);
                Reiterate = TRUE;
                break;

            default:
            case ELEMENT_TYPE_SENTINEL      :
            case ELEMENT_TYPE_END           :
                //_ASSERTE(!"Unknown Type");
                if(typ)
                {
                    char sz[64];
                    sprintf_s(sz,ARRAY_SIZE(sz),"/* UNKNOWN TYPE (0x%X)*/",typ);
                    appendStr(out, sz);
                }
                break;
        } // end switch
    } while(Reiterate);
    appendStr(out,asString(&Appendix));
    return(typePtr);
}

/******************************************************************/
const char* PrettyPrintClass(
    CQuickBytes *out,           // where to put the pretty printed string
    mdToken tk,                 // The class token to look up
    IMDInternalImport *pIMDI)   // ptr to IMDInternalImport class with ComSig
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
    }
    CONTRACTL_END;

    if(tk == mdTokenNil)  // Zero resolution scope for "somewhere here" TypeRefs
    {
        appendStr(out,"[*]");
        return(asString(out));
    }
    if(!pIMDI->IsValidToken(tk))
    {
        char str[1024];
        sprintf_s(str,ARRAY_SIZE(str)," [ERROR: INVALID TOKEN 0x%8.8X] ",tk);
        appendStr(out,str);
        return(asString(out));
    }
    switch(TypeFromToken(tk))
    {
        case mdtTypeRef:
        case mdtTypeDef:
            {
                const char *nameSpace = 0;
                const char *name = 0;
                mdToken tkEncloser;

                if (TypeFromToken(tk) == mdtTypeRef)
                {
                    if (FAILED(pIMDI->GetResolutionScopeOfTypeRef(tk, &tkEncloser)))
                    {
                        tkEncloser = mdTypeDefNil;
                    }
                    if (FAILED(pIMDI->GetNameOfTypeRef(tk, &nameSpace, &name)))
                    {
                        nameSpace = name = "Invalid TypeRef record";
                    }
                }
                else
                {
                    if (FAILED(pIMDI->GetNestedClassProps(tk,&tkEncloser)))
                    {
                        tkEncloser = mdTypeDefNil;
                    }
                    if (FAILED(pIMDI->GetNameOfTypeDef(tk, &name, &nameSpace)))
                    {
                        nameSpace = name = "Invalid TypeDef record";
                    }
                }
                if((tkEncloser == mdTokenNil) || RidFromToken(tkEncloser))
                {
                    PrettyPrintClass(out,tkEncloser,pIMDI);
                    if (TypeFromToken(tkEncloser) == mdtTypeRef || TypeFromToken(tkEncloser) == mdtTypeDef)
                    {
                        appendChar(out, '/');
                        //nameSpace = ""; //don't print namespaces for nested classes!
                    }
                }
                if (nameSpace && *nameSpace)
                {
                    appendStr(out, nameSpace);
                    appendChar(out, '.');
                }
                appendStr(out, name);
            }
            break;

        case mdtAssemblyRef:
            {
                LPCSTR szName = NULL;
                if (FAILED(pIMDI->GetAssemblyRefProps(tk,NULL,NULL,&szName,NULL,NULL,NULL,NULL)))
                {
                    szName = NULL;
                }
                if ((szName != NULL) && ((*szName) != 0 ))
                {
                    appendChar(out, '[');
                    appendStr(out,szName);
                    appendChar(out, ']');
                }
            }
            break;
        case mdtAssembly:
            {
                LPCSTR szName;
                if (FAILED(pIMDI->GetAssemblyProps(tk,NULL,NULL,NULL,&szName,NULL,NULL)))
                {
                    szName = NULL;
                }
                if ((szName != NULL) && ((*szName) != 0))
                {
                    appendChar(out, '[');
                    appendStr(out,szName);
                    appendChar(out, ']');
                }
            }
            break;
        case mdtModuleRef:
            {
                LPCSTR szName;
                if (FAILED(pIMDI->GetModuleRefProps(tk, &szName)))
                {
                    szName = NULL;
                }
                if ((szName != NULL) && ((*szName) != 0))
                {
                    appendChar(out, '[');
                    appendStr(out,".module ");
                    appendStr(out,szName);
                    appendChar(out, ']');
                }
            }
            break;

        case mdtTypeSpec:
            {
                ULONG cSig;
                PCCOR_SIGNATURE sig;
                if (FAILED(pIMDI->GetSigFromToken(tk, &cSig, &sig)))
                {
                    char tmp[64];
                    sprintf_s(tmp, ARRAY_SIZE(tmp), "/*Invalid %08X record*/", tk);
                    appendStr(out, tmp);
                }
                else
                {
                    PrettyPrintType(sig, out, pIMDI);
                }
            }
            break;

        case mdtModule:
            break;

        default:
            {
                char str[128];
                sprintf_s(str,ARRAY_SIZE(str)," [ERROR: INVALID TOKEN TYPE 0x%8.8X] ",tk);
                appendStr(out,str);
            }
    }
    return(asString(out));
}
