// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.IO.PortsTests;
using System.Threading.Tasks;
using Legacy.Support;
using Xunit;

namespace System.IO.Ports.Tests
{
    public class DiscardOutBuffer : PortsTest
    {
        //The string used with Write(str) to fill the input buffer
        private static readonly string s_DEFAULT_STRING = new string('H', TCSupport.MinimumBlockingByteCount);

        //The buffer length used whe filling the output buffer
        // This was set to 8, but the TX Fifo on a UART can swallow that completely, so you can't then tell if the data has been sent or not.
        private static readonly int s_DEFAULT_BUFFER_LENGTH = TCSupport.MinimumBlockingByteCount;

        #region Test Cases

        [ConditionalFact(typeof(DiscardOutBuffer), nameof(HasOneSerialPort), nameof(HasHardwareFlowControl))]
        public void OutBufferFilled_Discard_Once()
        {
            using (SerialPort com1 = new SerialPort(TCSupport.LocalMachineSerialInfo.FirstAvailablePortName))
            {
                Debug.WriteLine("Verifying Discard method after write buffer has been filled");
                com1.Open();
                com1.WriteTimeout = 500;
                com1.Handshake = Handshake.RequestToSend;

                Task task = Task.Run(() => WriteRndByteArray(com1, s_DEFAULT_BUFFER_LENGTH));

                TCSupport.WaitForWriteBufferToLoad(com1, s_DEFAULT_BUFFER_LENGTH);

                VerifyDiscard(com1);

                // Wait for write method to fail because of the discard
                Assert.Throws<AggregateException>(() => task.Wait(2000));
                VerifyWriteAborted(task);
            }
        }

        [ConditionalFact(typeof(DiscardOutBuffer), nameof(HasOneSerialPort), nameof(HasHardwareFlowControl))]
        public void OutBufferFilled_Discard_Multiple()
        {
            using (SerialPort com1 = new SerialPort(TCSupport.LocalMachineSerialInfo.FirstAvailablePortName))
            {
                Debug.WriteLine("Verifying call Discard method several times after output buffer has been filled");

                com1.Open();
                com1.WriteTimeout = 500;
                com1.Handshake = Handshake.RequestToSend;

                Task task = Task.Run(() => WriteRndByteArray(com1, s_DEFAULT_BUFFER_LENGTH));

                TCSupport.WaitForWriteBufferToLoad(com1, s_DEFAULT_BUFFER_LENGTH);

                VerifyDiscard(com1);
                VerifyDiscard(com1);
                VerifyDiscard(com1);

                // Wait for write method to fail because of the discard
                Assert.Throws<AggregateException>(() => task.Wait(2000));
                VerifyWriteAborted(task);
            }
        }

        [ConditionalFact(typeof(DiscardOutBuffer), nameof(HasOneSerialPort), nameof(HasHardwareFlowControl))]
        public void OutBufferFilled_Discard_Cycle()
        {
            using (SerialPort com1 = new SerialPort(TCSupport.LocalMachineSerialInfo.FirstAvailablePortName))
            {
                Debug.WriteLine(
                    "Verifying call Discard method after input buffer has been filled discarded and filled again");

                com1.Open();
                com1.WriteTimeout = 500;
                com1.Handshake = Handshake.RequestToSend;

                Task task = Task.Run(() => WriteRndByteArray(com1, s_DEFAULT_BUFFER_LENGTH));

                TCSupport.WaitForWriteBufferToLoad(com1, s_DEFAULT_BUFFER_LENGTH);

                VerifyDiscard(com1);

                // Wait for write method to fail because of the discard
                Assert.Throws<AggregateException>(() => task.Wait(2000));
                VerifyWriteAborted(task);

                Task task2 = Task.Run(() => WriteRndByteArray(com1, s_DEFAULT_BUFFER_LENGTH));

                TCSupport.WaitForWriteBufferToLoad(com1, s_DEFAULT_BUFFER_LENGTH);

                VerifyDiscard(com1);

                // Wait for write method to fail because of the discard
                Assert.Throws<AggregateException>(() => task2.Wait(2000));
                VerifyWriteAborted(task2);
            }
        }

        [ConditionalFact(typeof(DiscardOutBuffer), nameof(HasNullModem), nameof(HasHardwareFlowControl))]
        public void InAndOutBufferFilled_Discard()
        {
            using (SerialPort com1 = new SerialPort(TCSupport.LocalMachineSerialInfo.FirstAvailablePortName))
            using (SerialPort com2 = new SerialPort(TCSupport.LocalMachineSerialInfo.SecondAvailablePortName))
            {
                Debug.WriteLine("Verifying Discard method after input buffer has been filled");

                com1.Open();
                com2.Open();
                com1.WriteTimeout = 500;

                com1.Handshake = Handshake.RequestToSend;
                com2.Write(s_DEFAULT_STRING);

                // Wait for the data to pass from COM2 to com1
                TCSupport.WaitForReadBufferToLoad(com1, s_DEFAULT_STRING.Length);

                Task task = Task.Run(() => WriteRndByteArray(com1, s_DEFAULT_BUFFER_LENGTH));
                int origBytesToRead = com1.BytesToRead;

                TCSupport.WaitForWriteBufferToLoad(com1, s_DEFAULT_BUFFER_LENGTH);

                VerifyDiscard(com1);

                Assert.Equal(origBytesToRead, com1.BytesToRead);

                // Wait for write method to fail because of the discard
                Assert.Throws<AggregateException>(() => task.Wait(2000));
                VerifyWriteAborted(task);
            }
        }

        private void WriteRndByteArray(SerialPort com, int byteLength)
        {
            byte[] buffer = new byte[byteLength];
            Random rndGen = new Random();

            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] = (byte)rndGen.Next(0, 256);
            }

            // This will abort with an exception when the test calls DiscardOutBuffer
            // we will catch that exception on the Task.Wait()
            com.Write(buffer, 0, buffer.Length);
        }
        #endregion

        #region Verification for Test Cases
        private void VerifyWriteAborted(Task task)
        {
            // .NET Framework throws IOException, .NET throws OperationCanceledException
            Exception exception = task.Exception.InnerException;
            Assert.True(exception is OperationCanceledException || exception is IOException, $"Unexpected exception: {exception}");
        }

        private void VerifyDiscard(SerialPort com)
        {
            com.DiscardOutBuffer();
            Assert.Equal(0, com.BytesToWrite);
        }
        #endregion


    }
}
