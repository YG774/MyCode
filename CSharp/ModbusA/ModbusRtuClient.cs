using System.IO.Ports;
using System.Runtime.InteropServices;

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
        public bool CheckWriteResponseStrictly { get; set; } = true;

        public int ReadTimeout { get => SerialPort.ReadTimeout; set => SerialPort.ReadTimeout = value; }
        public int WriteTimeout { get => SerialPort.WriteTimeout; set => SerialPort.WriteTimeout = value; }

        readonly byte[] _readBuffer = new byte[512];
        readonly byte[] _writeBuffer = new byte[512];

        public ModbusRtuClient(SerialPort serialPort, int readTimeout, int writeTimeout)
        {
            ArgumentNullException.ThrowIfNull(serialPort);
            SerialPort = serialPort;
            SerialPort.ReadTimeout = readTimeout;
            SerialPort.WriteTimeout = writeTimeout;
        }

        private async Task<Memory<byte>> ReadRawAsync(byte slaveAddr, ModbusFunctionCode modbusFunctionCode, int start, int count)
        {
            byte[] sendBytes = _writeBuffer;
            sendBytes[0] = slaveAddr;
            ModbusHelper.EncodeReadPdu(sendBytes.AsSpan(1, 5), modbusFunctionCode, start, count);
            ushort crc = ModbusHelper.CalculateCRC(sendBytes.AsSpan(0, 6));
            sendBytes[6] = (byte)(crc & 0xFF);
            sendBytes[7] = (byte)(crc >> 8);
            int expectedByteLen = modbusFunctionCode is ModbusFunctionCode.ReadCoils or ModbusFunctionCode.ReadDiscreteInputs
                ? (count + 7) / 8
                : count * 2;
            if (DiscardInBufferEachTime)
                SerialPort.DiscardInBuffer();
            Stream stream = SerialPort.BaseStream;
            using (CancellationTokenSource writeCts = new(WriteTimeout))
            {
                await stream.WriteAsync(sendBytes.AsMemory(0, 8), writeCts.Token);
            }
            int expectedRecvLen = expectedByteLen + 5;
            byte[] recvBuffer = _readBuffer;
            int recvLen = 0, l;
            while (true)
            {
                if (recvLen >= expectedRecvLen)
                    throw new Exception($"received bytes length enough,but unexpected:{BitConverter.ToString(recvBuffer, 0, recvLen)}");
                using CancellationTokenSource readCts = new(ReadTimeout);
                readCts.Token.Register(SerialPort.DiscardInBuffer);
                l = await stream.ReadAsync(recvBuffer.AsMemory(recvLen), readCts.Token);
                recvLen += l;
                bool detectResult = ModbusHelper.DetectRecv(slaveAddr, modbusFunctionCode, expectedRecvLen, recvBuffer.AsSpan(0, recvLen));
                if (detectResult)
                {
                    byte recvFc = recvBuffer[1];
                    if (recvFc == (byte)modbusFunctionCode)
                        return recvBuffer.AsMemory(3, expectedByteLen);
                    else if (recvFc == (byte)modbusFunctionCode + 0x80)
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

        public Task<Memory<byte>> ReadCoilsRawAsync(byte slaveAddr, int start, int count)
            => ReadRawAsync(slaveAddr, ModbusFunctionCode.ReadCoils, start, count);

        public async Task<bool[]> ReadCoilsAsync(byte slaveAddr, int start, int count)
        {
            Memory<byte> memory = await ReadCoilsRawAsync(slaveAddr, start, count);
            return ModbusHelper.CreateBoolArray(memory, count);
        }

        public Task<Memory<byte>> ReadDiscreteInputsRawAsync(byte slaveAddr, int start, int count)
            => ReadRawAsync(slaveAddr, ModbusFunctionCode.ReadDiscreteInputs, start, count);

        public async Task<bool[]> ReadDiscreteInputsAsync(byte slaveAddr, int start, int count)
        {
            Memory<byte> memory = await ReadDiscreteInputsRawAsync(slaveAddr, start, count);
            return ModbusHelper.CreateBoolArray(memory, count);
        }

        public Task<Memory<byte>> ReadHoldingRegistersRawAsync(byte slaveAddr, int start, int count)
            => ReadRawAsync(slaveAddr, ModbusFunctionCode.ReadHoldingRegisters, start, count);

        public async Task<short[]> ReadHoldingRegistersAsync(byte slaveAddr, int start, int count, bool littleEndian = false)
        {
            Memory<byte> memory = await ReadHoldingRegistersRawAsync(slaveAddr, start, count);
            return ModbusHelper.CreateShortArray(memory, count, littleEndian);
        }

        public Task<Memory<byte>> ReadInputRegistersRawAsync(byte slaveAddr, int start, int count)
            => ReadRawAsync(slaveAddr, ModbusFunctionCode.ReadInputRegisters, start, count);

        public async Task<short[]> ReadInputRegistersAsync(byte slaveAddr, int start, int count, bool littleEndian = false)
        {
            Memory<byte> memory = await ReadInputRegistersRawAsync(slaveAddr, start, count);
            return ModbusHelper.CreateShortArray(memory, count, littleEndian);
        }

        private async Task SendWriteRequestAsync(byte slaveAddr, ModbusFunctionCode modbusFunctionCode, int frameLen)
        {
            byte[] sendBytes = _writeBuffer;
            sendBytes[0] = slaveAddr;
            ushort crc = ModbusHelper.CalculateCRC(sendBytes.AsSpan(0, frameLen - 2));
            sendBytes[frameLen - 2] = (byte)(crc & 0xFF);
            sendBytes[frameLen - 1] = (byte)(crc >> 8);
            if (DiscardInBufferEachTime)
                SerialPort.DiscardInBuffer();
            Stream stream = SerialPort.BaseStream;
            using (CancellationTokenSource writeCts = new(WriteTimeout))
            {
                await stream.WriteAsync(sendBytes.AsMemory(0, frameLen), writeCts.Token);
            }
            if (slaveAddr == 0)
                return;
            int expectedRecvLen = modbusFunctionCode == ModbusFunctionCode.MaskWriteRegister ? 10 : 8;
            byte[] recvBuffer = _readBuffer;
            int recvLen = 0, l;
            while (true)
            {
                if (recvLen >= expectedRecvLen)
                    throw new Exception($"received bytes length enough,but unexpected:{BitConverter.ToString(recvBuffer, 0, recvLen)}");
                using CancellationTokenSource readCts = new(ReadTimeout);
                readCts.Token.Register(SerialPort.DiscardInBuffer);
                l = await stream.ReadAsync(recvBuffer.AsMemory(recvLen), readCts.Token);
                recvLen += l;
                bool detectResult = ModbusHelper.DetectRecv(slaveAddr, modbusFunctionCode, expectedRecvLen, recvBuffer.AsSpan(0, recvLen));
                if (detectResult)
                {
                    byte recvFc = recvBuffer[1];
                    if (recvFc == (byte)modbusFunctionCode)
                    {
                        if (CheckWriteResponseStrictly && !recvBuffer.AsSpan(0, expectedRecvLen - 2).SequenceEqual(sendBytes.AsSpan(0, expectedRecvLen - 2)))
                            throw new Exception($"Write response mismatch, send:{BitConverter.ToString(sendBytes, 0, frameLen)}, recv:{BitConverter.ToString(recvBuffer, 0, recvLen)}");
                        return;
                    }
                    else if (recvFc == (byte)modbusFunctionCode + 0x80)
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

        public Task WriteSingleCoilAsync(byte slaveAddr, int coilAddr, bool coil)
        {
            ModbusHelper.EncodeWriteSingleCoilPdu(_writeBuffer.AsSpan(1, 5), coilAddr, coil);
            return SendWriteRequestAsync(slaveAddr, ModbusFunctionCode.WriteSingleCoil, 8);
        }

        public Task WriteSingleRegisterAsync(byte slaveAddr, int registerAddr, short value)
        {
            ModbusHelper.EncodeWriteSingleRegisterPdu(_writeBuffer.AsSpan(1, 5), registerAddr, value);
            return SendWriteRequestAsync(slaveAddr, ModbusFunctionCode.WriteSingleRegister, 8);
        }

        public Task WriteMultipleCoilsAsync(byte slaveAddr, int writeAddr, ReadOnlySpan<byte> coils, int coilLen)
        {
            ModbusHelper.EncodeWriteMultipleCoilsPdu(_writeBuffer.AsSpan(1), writeAddr, coils, coilLen);
            int byteLen = (coilLen + 7) / 8;
            int frameLen = byteLen + 9;
            return SendWriteRequestAsync(slaveAddr, ModbusFunctionCode.WriteMultipleCoils, frameLen);
        }

        public Task WriteMultipleCoilsAsync(byte slaveAddr, int writeAddr, bool[] coils)
        {
            ModbusHelper.EncodeWriteMultipleCoilsPdu(_writeBuffer.AsSpan(1), writeAddr, coils);
            int byteLen = (coils.Length + 7) / 8;
            int frameLen = byteLen + 9;
            return SendWriteRequestAsync(slaveAddr, ModbusFunctionCode.WriteMultipleCoils, frameLen);
        }

        public Task WriteMultipleRegistersAsync(byte slaveAddr, int writeAddr, ReadOnlySpan<byte> registers)
        {
            ModbusHelper.EncodeWriteMultipleRegistersPdu(_writeBuffer.AsSpan(1), writeAddr, registers);
            int frameLen = registers.Length + 9;
            return SendWriteRequestAsync(slaveAddr, ModbusFunctionCode.WriteMultipleRegisters, frameLen);
        }

        public Task WriteMultipleRegistersAsync(byte slaveAddr, int writeAddr, ReadOnlySpan<short> registers, bool littleEndian = false)
        {
            ModbusHelper.EncodeWriteMultipleRegistersPdu(_writeBuffer.AsSpan(1), writeAddr, registers, littleEndian);
            int frameLen = registers.Length * 2 + 9;
            return SendWriteRequestAsync(slaveAddr, ModbusFunctionCode.WriteMultipleRegisters, frameLen);
        }

        public Task WriteMultipleRegistersAsync<T>(byte slaveAddr, int writeAddr, ReadOnlySpan<T> registers) where T : unmanaged
        {
            ModbusHelper.EncodeWriteMultipleRegistersPdu(_writeBuffer.AsSpan(1), writeAddr, registers);
            int frameLen = MemoryMarshal.AsBytes(registers).Length + 9;
            return SendWriteRequestAsync(slaveAddr, ModbusFunctionCode.WriteMultipleRegisters, frameLen);
        }

        private async Task<Memory<byte>> SendReadWriteMultipleRegistersAsync(byte slaveAddr, int readCount, int frameLen)
        {
            byte[] sendBytes = _writeBuffer;
            sendBytes[0] = slaveAddr;
            ushort crc = ModbusHelper.CalculateCRC(sendBytes.AsSpan(0, frameLen - 2));
            sendBytes[frameLen - 2] = (byte)(crc & 0xFF);
            sendBytes[frameLen - 1] = (byte)(crc >> 8);
            int expectedByteLen = readCount * 2;
            if (DiscardInBufferEachTime)
                SerialPort.DiscardInBuffer();
            Stream stream = SerialPort.BaseStream;
            using (CancellationTokenSource writeCts = new(WriteTimeout))
            {
                await stream.WriteAsync(sendBytes.AsMemory(0, frameLen), writeCts.Token);
            }
            int expectedRecvLen = expectedByteLen + 5;
            byte[] recvBuffer = _readBuffer;
            int recvLen = 0, l;
            ModbusFunctionCode modbusFunctionCode = ModbusFunctionCode.ReadWriteMultipleRegisters;
            while (true)
            {
                if (recvLen >= expectedRecvLen)
                    throw new Exception($"received bytes length enough,but unexpected:{BitConverter.ToString(recvBuffer, 0, recvLen)}");
                using CancellationTokenSource readCts = new(ReadTimeout);
                readCts.Token.Register(SerialPort.DiscardInBuffer);
                l = await stream.ReadAsync(recvBuffer.AsMemory(recvLen), readCts.Token);
                recvLen += l;
                bool detectResult = ModbusHelper.DetectRecv(slaveAddr, modbusFunctionCode, expectedRecvLen, recvBuffer.AsSpan(0, recvLen));
                if (detectResult)
                {
                    byte recvFc = recvBuffer[1];
                    if (recvFc == (byte)modbusFunctionCode)
                        return recvBuffer.AsMemory(3, expectedByteLen);
                    else if (recvFc == (byte)modbusFunctionCode + 0x80)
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

        public Task<Memory<byte>> ReadWriteMultipleRegistersRawAsync(byte slaveAddr, int readAddr, int readCount, int writeAddr, ReadOnlySpan<byte> registers)
        {
            ModbusHelper.EncodeReadWriteMultipleRegistersPdu(_writeBuffer.AsSpan(1), readAddr, readCount, writeAddr, registers);
            int frameLen = registers.Length + 13;
            return SendReadWriteMultipleRegistersAsync(slaveAddr, readCount, frameLen);
        }

        public Task<short[]> ReadWriteMultipleRegistersAsync(byte slaveAddr, int readAddr, int readCount, int writeAddr, ReadOnlySpan<short> registers, bool littleEndian = false)
        {
            ModbusHelper.EncodeReadWriteMultipleRegistersPdu(_writeBuffer.AsSpan(1), readAddr, readCount, writeAddr, registers, littleEndian);
            int frameLen = registers.Length * 2 + 13;
            Task<Memory<byte>> task = SendReadWriteMultipleRegistersAsync(slaveAddr, readCount, frameLen);
            return CreateShortArrayAsync(task, readCount, littleEndian);
        }

        public Task MaskWriteRegisterAsync(byte slaveAddr, int writeAddr, short andMask, short orMask)
        {
            ModbusHelper.EncodeMaskWriteRegisterPdu(_writeBuffer.AsSpan(1, 7), writeAddr, andMask, orMask);
            return SendWriteRequestAsync(slaveAddr, ModbusFunctionCode.MaskWriteRegister, 10);
        }

        private static async Task<short[]> CreateShortArrayAsync(Task<Memory<byte>> task, int count, bool littleEndian)
        {
            Memory<byte> memory = await task;
            return ModbusHelper.CreateShortArray(memory, count, littleEndian);
        }
    }
}
