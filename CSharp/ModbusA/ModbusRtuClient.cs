using System.IO.Ports;

namespace ModbusA
{
    /*
     从机地址0用于广播，不需要回应。
     从机地址248-255,用户自定义功能。
     */
    public class ModbusRtuClient
    {
        public SerialPort SerialPort { get; }

        public bool DiscardInBufferEachTime { get; set; } = false;

        public int ReadTimeOut { get => SerialPort.ReadTimeout; set => SerialPort.ReadTimeout = value; }
        public int WriteTimeout { get => SerialPort.WriteTimeout; set => SerialPort.WriteTimeout = value; }

        byte[] _readBuffer = new byte[512];
        byte[] _writeBuffer = new byte[512];

        public ModbusRtuClient(SerialPort serialPort, int readTimeout, int writeTimeout)
        {
            ArgumentNullException.ThrowIfNull(serialPort);
            SerialPort = serialPort;
            SerialPort.ReadTimeout = readTimeout;
            SerialPort.WriteTimeout = writeTimeout;
        }

        private void EnsureReadBufferLength(int length)
        {
            if (_readBuffer.Length < length)
            {
                _readBuffer = new byte[Math.Max(_readBuffer.Length * 2, length)];
            }
        }

        private void EnsureWriteBufferLength(int length)
        {
            if (_writeBuffer.Length < length)
            {
                _writeBuffer = new byte[Math.Max(_writeBuffer.Length * 2, length)];
            }
        }

        public async Task<Memory<byte>> ReadCoilsAsync(byte slaveAddr, int start, int count)
        {
            EnsureWriteBufferLength(8);
            byte[] sendBytes = _writeBuffer;
            sendBytes[0] = slaveAddr;
            ModbusHelper.EncodeReadCoilsPdu(sendBytes.AsSpan(1, 5), start, count);
            ushort crc = ModbusHelper.CalculateCRC(sendBytes.AsSpan(0, 6));
            sendBytes[6] = (byte)(crc & 0xFF);
            sendBytes[7] = (byte)(crc >> 8);
            if (DiscardInBufferEachTime)
                SerialPort.DiscardInBuffer();
            using (CancellationTokenSource writeCts = new(WriteTimeout))
            {
                await SerialPort.BaseStream.WriteAsync(sendBytes.AsMemory(0, 8), writeCts.Token);
            }
            int expectedByteLen = (count + 7) / 8;
            int expectedRecvLen = expectedByteLen + 5;
            EnsureReadBufferLength(expectedRecvLen);
            byte[] recvBuffer = _readBuffer;
            int recvLen = 0, l;
            while (true)
            {
                if (recvLen >= expectedRecvLen)
                    throw new Exception($"received bytes length encough,but unexpected:{BitConverter.ToString(recvBuffer, 0, recvLen)}");
                using CancellationTokenSource readCts = new(ReadTimeOut);
                readCts.Token.Register(SerialPort.DiscardInBuffer);
                l = await SerialPort.BaseStream.ReadAsync(recvBuffer.AsMemory(recvLen), readCts.Token);
                recvLen += l;
                bool detectResult = ModbusHelper.DetectRecv(slaveAddr, ModbusFunctionCode.ReadCoils, expectedRecvLen, recvBuffer.AsSpan(0, recvLen));
                if (detectResult)
                {
                    byte recvFc = recvBuffer[1];
                    if (recvFc == (byte)ModbusFunctionCode.ReadCoils)
                        return recvBuffer.AsMemory(3, expectedByteLen);
                    else if (recvFc == (byte)ModbusFunctionCode.ReadCoils + 0x80)
                    {
                        byte exceptionCode = recvBuffer[2];
                        ModbusExceptionCode modbusExceptionCode = (ModbusExceptionCode)exceptionCode;
                        throw new Exception($"ModbusExceptionCode is {exceptionCode},{modbusExceptionCode}");
                    }
                    else
                        throw new Exception("Internal error");
                }
            }
        }

        // public async Task<bool[]> ReadColisAsync(byte slaveAddr, int start, int count)
        // {
        //     Memory<byte> memory = await ReadColisAsync(slaveAddr, start, count);
        //     return ModbusHelper.CreateBoolArray(memory, count);
        // }

        // public async Task<Memory<byte>> ReadInputColisBytesAsync(byte slaveAddr, int start, int count)
        // {
        //     if (start < 0 || start > ushort.MaxValue)
        //         throw new ArgumentOutOfRangeException(nameof(start));
        //     if (count < 0 || count > ushort.MaxValue)
        //         throw new ArgumentOutOfRangeException(nameof(count));
        // }
    }
}
