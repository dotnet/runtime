// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

namespace System.DirectoryServices.Protocols
{
    internal static class LdapPal
    {
        internal static void CancelDirectoryAsyncOperation(ConnectionHandle ldapHandle, int messagId)
        {
            // SAFETY: To be audited
            unsafe
            {
                Interop.Ldap.ldap_abandon(ldapHandle, messagId);
            }
        }

        internal static int AddDirectoryEntry(ConnectionHandle ldapHandle, string dn, IntPtr attrs, IntPtr servercontrol, IntPtr clientcontrol, ref int messageNumber)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_add(ldapHandle, dn, attrs, servercontrol, clientcontrol, ref messageNumber);
            }
        }

        internal static int CompareDirectoryEntries(ConnectionHandle ldapHandle, string dn, string attributeName, string _ /*strValue*/, BerVal binaryValue, IntPtr servercontrol, IntPtr clientcontrol, ref int messageNumber)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_compare(ldapHandle, dn, attributeName, binaryValue, servercontrol, clientcontrol, ref messageNumber);
            }
        }

        internal static void FreeDirectoryControl(IntPtr control)
        {
            // SAFETY: To be audited
            unsafe
            {
                Interop.Ldap.ldap_control_free(control);
            }
        }

        internal static void FreeDirectoryControls(IntPtr value)
        {
            // SAFETY: To be audited
            unsafe
            {
                Interop.Ldap.ldap_controls_free(value);
            }
        }

        internal static int DeleteDirectoryEntry(ConnectionHandle ldapHandle, string dn, IntPtr servercontrol, IntPtr clientcontrol, ref int messageNumber)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_delete_ext(ldapHandle, dn, servercontrol, clientcontrol, ref messageNumber);
            }
        }

        internal static int ExtendedDirectoryOperation(ConnectionHandle ldapHandle, string oid, BerVal data, IntPtr servercontrol, IntPtr clientcontrol, ref int messageNumber)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_extended_operation(ldapHandle, oid, data, servercontrol, clientcontrol, ref messageNumber);
            }
        }

        internal static IntPtr GetFirstAttributeFromEntry(ConnectionHandle ldapHandle, IntPtr result, ref IntPtr address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_first_attribute(ldapHandle, result, ref address);
            }
        }

        internal static IntPtr GetFirstEntryFromResult(ConnectionHandle ldapHandle, IntPtr result)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_first_entry(ldapHandle, result);
            }
        }

        internal static IntPtr GetFirstReferenceFromResult(ConnectionHandle ldapHandle, IntPtr result)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_first_reference(ldapHandle, result);
            }
        }

        internal static IntPtr GetDistinguishedName(ConnectionHandle ldapHandle, IntPtr result)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_get_dn(ldapHandle, result);
            }
        }

        internal static int GetLastErrorFromConnection(ConnectionHandle ldapHandle)
        {
            int result = 0;
            // SAFETY: To be audited
            unsafe
            {
                Interop.Ldap.ldap_get_option_int(ldapHandle, LdapOption.LDAP_OPT_ERROR_NUMBER, ref result);
            }
            return result;
        }

        internal static int GetBoolOption(ConnectionHandle ldapHandle, LdapOption option, ref bool outValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_get_option_bool(ldapHandle, option, ref outValue);
            }
        }

        internal static int GetIntOption(ConnectionHandle ldapHandle, LdapOption option, ref int outValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_get_option_int(ldapHandle, option, ref outValue);
            }
        }

        internal static int GetPtrOption(ConnectionHandle ldapHandle, LdapOption option, ref IntPtr outValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_get_option_ptr(ldapHandle, option, ref outValue);
            }
        }

        internal static int GetSecurityHandleOption(ConnectionHandle ldapHandle, LdapOption option, ref SecurityHandle outValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_get_option_sechandle(ldapHandle, option, ref outValue);
            }
        }

        // This option is not supported on Linux, so it would most likely throw.
        internal static int GetSecInfoOption(ConnectionHandle ldapHandle, LdapOption option, SecurityPackageContextConnectionInformation outValue)
        {
            fixed (void* outValuePtr = outValue)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Interop.Ldap.ldap_get_option_secInfo(ldapHandle, option, outValuePtr);
                }
            }
        }

        internal static IntPtr GetValuesFromAttribute(ConnectionHandle ldapHandle, IntPtr result, string name)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_get_values_len(ldapHandle, result, name);
            }
        }

        internal static void FreeMemory(IntPtr outValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                Interop.Ldap.ldap_memfree(outValue);
            }
        }

        internal static void FreeMessage(IntPtr outValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                Interop.Ldap.ldap_msgfree(outValue);
            }
        }

        internal static int ModifyDirectoryEntry(ConnectionHandle ldapHandle, string dn, IntPtr attrs, IntPtr servercontrol, IntPtr clientcontrol, ref int messageNumber)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_modify(ldapHandle, dn, attrs, servercontrol, clientcontrol, ref messageNumber);
            }
        }

        internal static IntPtr GetNextAttributeFromResult(ConnectionHandle ldapHandle, IntPtr result, IntPtr address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_next_attribute(ldapHandle, result, address);
            }
        }

        internal static IntPtr GetNextEntryFromResult(ConnectionHandle ldapHandle, IntPtr result)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_next_entry(ldapHandle, result);
            }
        }

        internal static IntPtr GetNextReferenceFromResult(ConnectionHandle ldapHandle, IntPtr result)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_next_reference(ldapHandle, result);
            }
        }

        internal static int ParseExtendedResult(ConnectionHandle ldapHandle, IntPtr result, ref IntPtr oid, ref IntPtr data, byte freeIt)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_parse_extended_result(ldapHandle, result, ref oid, ref data, freeIt);
            }
        }

        internal static int ParseReference(ConnectionHandle ldapHandle, IntPtr result, ref IntPtr referrals)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_parse_reference(ldapHandle, result, ref referrals, IntPtr.Zero, 0);
            }
        }

        internal static int ParseResult(ConnectionHandle ldapHandle, IntPtr result, ref int serverError, ref IntPtr dn, ref IntPtr message, ref IntPtr referral, ref IntPtr control, byte freeIt)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_parse_result(ldapHandle, result, ref serverError, ref dn, ref message, ref referral, ref control, freeIt);
            }
        }

        internal static int ParseResultReferral(ConnectionHandle ldapHandle, IntPtr result, IntPtr serverError, IntPtr dn, IntPtr message, ref IntPtr referral, IntPtr control, byte freeIt)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_parse_result_referral(ldapHandle, result, serverError, dn, message, ref referral, control, freeIt);
            }
        }

        internal static int RenameDirectoryEntry(ConnectionHandle ldapHandle, string dn, string newRdn, string newParentDn, int deleteOldRdn, IntPtr servercontrol, IntPtr clientcontrol, ref int messageNumber)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_rename(ldapHandle, dn, newRdn, newParentDn, deleteOldRdn, servercontrol, clientcontrol, ref messageNumber);
            }
        }

        internal static int GetResultFromAsyncOperation(ConnectionHandle ldapHandle, int messageId, int all, LDAP_TIMEVAL timeout, ref IntPtr Message)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_result(ldapHandle, messageId, all, timeout, ref Message);
            }
        }

        internal static int ResultToErrorCode(ConnectionHandle ldapHandle, IntPtr result, int freeIt)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_result2error(ldapHandle, result, freeIt);
            }
        }

        internal static int SearchDirectory(ConnectionHandle ldapHandle, string dn, int scope, string filter, IntPtr attributes, bool attributeOnly, IntPtr servercontrol, IntPtr clientcontrol, int timelimit, int sizelimit, ref int messageNumber)
        {
            LDAP_TIMEVAL searchTimeout = new LDAP_TIMEVAL
            {
                // zero must not be passed otherwise libldap returns LDAP_PARAM_ERROR; -1 means no time limit
                tv_sec = new CLong(timelimit < 1 ? -1 : timelimit)
            };

            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_search(ldapHandle, dn, scope, filter, attributes, attributeOnly, servercontrol, clientcontrol, searchTimeout, sizelimit, ref messageNumber);
            }
        }
        internal static int SetBoolOption(ConnectionHandle ld, LdapOption option, bool value)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_set_option_bool(ld, option, value);
            }
        }

        // This option is not supported in Linux, so it would most likely throw.
        internal static int SetClientCertOption(ConnectionHandle ldapHandle, LdapOption option, QUERYCLIENTCERT outValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_set_option_clientcert(ldapHandle, option, outValue);
            }
        }

        internal static int SetIntOption(ConnectionHandle ld, LdapOption option, ref int inValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_set_option_int(ld, option, ref inValue);
            }
        }

        internal static int SetPtrOption(ConnectionHandle ldapHandle, LdapOption option, ref IntPtr inValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_set_option_ptr(ldapHandle, option, ref inValue);
            }
        }

        internal static int SetStringOption(ConnectionHandle ldapHandle, LdapOption option, string inValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_set_option_string(ldapHandle, option, inValue);
            }
        }

        internal static int SetReferralOption(ConnectionHandle ldapHandle, LdapOption option, ref LdapReferralCallback outValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_set_option_referral(ldapHandle, option, ref outValue);
            }
        }

        internal static int SetTimevalOption(ConnectionHandle ldapHandle, LdapOption option, ref LDAP_TIMEVAL inValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_set_option_timeval(ldapHandle, option, ref inValue);
            }
        }

        // This option is not supported in Linux, so it would most likely throw.
        internal static int SetServerCertOption(ConnectionHandle ldapHandle, LdapOption option, VERIFYSERVERCERT outValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ldap_set_option_servercert(ldapHandle, option, outValue);
            }
        }

        internal static int BindToDirectory(ConnectionHandle ld, string who, string passwd)
        {
            IntPtr passwordPtr = IntPtr.Zero;
            try
            {
                passwordPtr = LdapPal.StringToPtr(passwd);
                // SAFETY: To be audited
                unsafe
                {
                    BerVal passwordBerval = new BerVal
                    {
                        bv_len = new CLong(MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)passwordPtr).Length),
                        bv_val = passwordPtr,
                    };

                    return Interop.Ldap.ldap_sasl_bind(ld, who, Interop.LDAP_SASL_SIMPLE, passwordBerval, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                }
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(passwordPtr);
                }
            }
        }

        internal static int StartTls(ConnectionHandle ldapHandle, ref int serverReturnValue, ref IntPtr message, IntPtr serverControls, IntPtr clientControls)
        {
            // Windows and Linux have different signatures for ldap_start_tls_s.
            // On Linux, we don't have a serverReturnValue or the message/result parameter.
            //
            // So in the PAL here, just emulate.

            int error;
            // SAFETY: To be audited
            unsafe
            {
                error = Interop.Ldap.ldap_start_tls(ldapHandle, serverControls, clientControls);
            }

            // On Windows, serverReturnValue only has meaning if the result code is LDAP_OTHER.
            // If OpenLDAP returns that, we don't have a better code, so assign that through.
            // If we get any other error, assign serverReturnValue to 0 since it shouldn't be read.
            if (error == (int)ResultCode.Other)
            {
                serverReturnValue = error;
            }
            else
            {
                serverReturnValue = 0;
            }

            // We don't have a referrer/message/result value, so just set it to NULL.
            message = IntPtr.Zero;
            return error;
        }

        // openldap doesn't have a ldap_stop_tls function. Returning true as no-op for Linux.
        internal static byte StopTls(ConnectionHandle _/*ldapHandle*/) => 1;

        internal static void FreeValue(IntPtr referral)
        {
            // SAFETY: To be audited
            unsafe
            {
                Interop.Ldap.ldap_value_free(referral);
            }
        }

        internal static void FreeAttributes(IntPtr berelement)
        {
            // SAFETY: To be audited
            unsafe
            {
                Interop.Ldap.ldap_value_free_len(berelement);
            }
        }

        internal static string PtrToString(IntPtr requestName)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Marshal.PtrToStringAnsi(requestName);
            }
        }

        internal static IntPtr StringToPtr(string s) => Marshal.StringToHGlobalAnsi(s);

#pragma warning disable IDE0060
        /// <summary>
        /// Function that will be sent to the Sasl interactive bind procedure which will resolve all Sasl challenges
        /// that get passed in by using the defaults that we get passed in.
        /// </summary>
        /// <param name="ldapHandle">The connection handle to the LDAP server.</param>
        /// <param name="flags"></param>
        /// <param name="defaultsPtr">Pointer to the defaults structure that was sent to sasl_interactive_bind</param>
        /// <param name="interactPtr">Pointer to the challenge we need to resolve</param>
        /// <returns></returns>
        internal static int SaslInteractionProcedure(IntPtr ldapHandle, uint flags, IntPtr defaultsPtr, IntPtr interactPtr)
        {
            if (ldapHandle == IntPtr.Zero)
            {
                return -9; // Parameter Error
            }
            // Convert pointers into managed structures.
            IntPtr currentInteractPtr = interactPtr;
            SaslInteractiveChallenge interactChallenge;
            SaslDefaultCredentials defaults;
            // SAFETY: To be audited
            unsafe
            {
                interactChallenge = Marshal.PtrToStructure<SaslInteractiveChallenge>(currentInteractPtr);
                defaults = Marshal.PtrToStructure<SaslDefaultCredentials>(defaultsPtr);
            }

            // loop through all of the challenges that were sent through the interactChallenge.
            while (interactChallenge.saslChallengeType != (int)SaslChallengeType.SASL_CB_LIST_END)
            {
                // use defaults to fix the challenge type
                switch (interactChallenge.saslChallengeType)
                {
                    case (int)SaslChallengeType.SASL_CB_GETREALM:
                        interactChallenge.defresult = defaults.realm;
                        break;
                    case (int)SaslChallengeType.SASL_CB_AUTHNAME:
                        interactChallenge.defresult = defaults.authcid;
                        break;
                    case (int)SaslChallengeType.SASL_CB_PASS:
                        interactChallenge.defresult = defaults.passwd;
                        break;
                    case (int)SaslChallengeType.SASL_CB_USER:
                        interactChallenge.defresult = defaults.authzid;
                        break;
                }

                if (!string.IsNullOrEmpty(interactChallenge.defresult))
                {
                    interactChallenge.result = Marshal.StringToHGlobalAnsi(interactChallenge.defresult);
                    interactChallenge.len = interactChallenge != null ? (uint)interactChallenge.defresult.Length : 0;
                }

                // Move to next interact challenge
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr(interactChallenge, currentInteractPtr, false);
                    currentInteractPtr = IntPtr.Add(currentInteractPtr, Marshal.SizeOf<SaslInteractiveChallenge>());
                    interactChallenge = Marshal.PtrToStructure<SaslInteractiveChallenge>(currentInteractPtr);
                }
            }

            return 0;
        }
#pragma warning restore IDE0060
    }
}
