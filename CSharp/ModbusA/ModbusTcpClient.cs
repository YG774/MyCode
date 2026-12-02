using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace ModbusA;

public class ModbusTcpClient
{
    public Socket Socket { get; set; } = new Socket(SocketType.Stream, ProtocolType.Tcp);

    public bool ClearReceiveBufferEachTime { get; set; } = true;
    public bool CheckWriteResponseStrictly { get; set; } = true;
    public byte DefaultUnitId { get; set; } = 1;
    public ushort TransactionId { get; set; } = 0;

    public int ReceiveTimeout { get; set; } = 3000;
    public int SendTimeout { get; set; } = 3000;

    readonly byte[] _readBuffer = new byte[512];
    readonly byte[] _writeBuffer = new byte[512];

    public ValueTask ConnectAsync(string ip, int port, CancellationToken token = default)
    {
        var socket = Socket;
        if (!socket.Connected)
        {
            socket.Dispose();
            Socket = new(SocketType.Stream, ProtocolType.Tcp);
            return Socket.ConnectAsync(ip, port, token);
        }
        else
            return ValueTask.CompletedTask;
    }

    public ValueTask DisconnectAsync(CancellationToken token = default)
    {
        var socket = Socket;
        if (socket.Connected)
            return socket.DisconnectAsync(false, token);
        return ValueTask.CompletedTask;
    }

    public async Task<Memory<byte>> ReadRawAsync(ModbusFunctionCode modbusFunctionCode, int start, int count, byte? unitId = null)
    {
        byte uId = unitId ?? DefaultUnitId;
        ushort tid = TransactionId++;
        byte[] sendBytes = _writeBuffer;
        int frameLen = 12;
        sendBytes[0] = (byte)(tid >> 8);
        sendBytes[1] = (byte)tid;
        sendBytes[2] = 0;
        sendBytes[3] = 0;
        sendBytes[4] = (byte)((frameLen - 6) >> 8);
        sendBytes[5] = (byte)(frameLen - 6);
        sendBytes[6] = uId;
        ModbusHelper.EncodeReadPdu(sendBytes.AsSpan(7, frameLen - 7), modbusFunctionCode, start, count);
        int expectedByteLen = modbusFunctionCode is ModbusFunctionCode.ReadCoils or ModbusFunctionCode.ReadDiscreteInputs
            ? (count + 7) / 8
            : count * 2;
        var socket = Socket;
        while (ClearReceiveBufferEachTime && socket.Available > 0)
            socket.Receive(_readBuffer, 0, Math.Min(_readBuffer.Length, socket.Available), SocketFlags.None);
        using (CancellationTokenSource writeCts = new(SendTimeout))
        {
            int sendLen = 0, len = 0;
            do
            {
                len = await socket.SendAsync(sendBytes.AsMemory(sendLen, frameLen - sendLen), writeCts.Token);
                if (len == 0)
                {
                    socket.Close();
                    throw new Exception("Connection disconnected");
                }
                sendLen += len;
            }
            while (sendLen < frameLen);
        }
        int expectedRecvLen = expectedByteLen + 9;
        byte[] recvBuffer = _readBuffer;
        int recvLen = 0, l;
        while (true)
        {
            if (recvLen >= expectedRecvLen)
                throw new Exception($"received bytes length enough,but unexpected:{BitConverter.ToString(recvBuffer, 0, recvLen)}");
            using CancellationTokenSource readCts = new(ReceiveTimeout);
            l = await socket.ReceiveAsync(recvBuffer.AsMemory(recvLen), readCts.Token);
            if (l == 0)
            {
                socket.Close();
                throw new Exception("Connection disconnected");
            }
            recvLen += l;
            bool detectResult = ModbusHelper.DetectTcpRecv(tid, uId, modbusFunctionCode, expectedRecvLen, recvBuffer.AsSpan(0, recvLen));
            if (detectResult)
            {
                byte recvFc = recvBuffer[7];
                if (recvFc == (byte)modbusFunctionCode)
                    return recvBuffer.AsMemory(9, expectedByteLen);
                else if (recvFc == (byte)modbusFunctionCode + 0x80)
                {
                    byte exceptionCode = recvBuffer[8];
                    ModbusExceptionCode modbusExceptionCode = (ModbusExceptionCode)exceptionCode;
                    throw new Exception($"ModbusExceptionCode is {exceptionCode},{modbusExceptionCode}");
                }
                else
                    throw new Exception("Internal error");
            }
        }
    }

    public Task<Memory<byte>> ReadCoilsRawAsync(int start, int count, byte? unitId = null)
        => ReadRawAsync(ModbusFunctionCode.ReadCoils, start, count, unitId);

    public async Task<bool[]> ReadCoilsAsync(int start, int count, byte? unitId = null)
    {
        Memory<byte> memory = await ReadCoilsRawAsync(start, count, unitId);
        return ModbusHelper.CreateBoolArray(memory, count);
    }

    public Task<Memory<byte>> ReadDiscreteInputsRawAsync(int start, int count, byte? unitId = null)
        => ReadRawAsync(ModbusFunctionCode.ReadDiscreteInputs, start, count, unitId);

    public async Task<bool[]> ReadDiscreteInputsAsync(int start, int count, byte? unitId = null)
    {
        Memory<byte> memory = await ReadDiscreteInputsRawAsync(start, count, unitId);
        return ModbusHelper.CreateBoolArray(memory, count);
    }

    public Task<Memory<byte>> ReadHoldingRegistersRawAsync(int start, int count, byte? unitId = null)
        => ReadRawAsync(ModbusFunctionCode.ReadHoldingRegisters, start, count, unitId);

    public async Task<short[]> ReadHoldingRegistersAsync(int start, int count, bool littleEndian = false, byte? unitId = null)
    {
        Memory<byte> memory = await ReadHoldingRegistersRawAsync(start, count, unitId);
        return ModbusHelper.CreateShortArray(memory, count, littleEndian);
    }

    public Task<Memory<byte>> ReadInputRegistersRawAsync(int start, int count, byte? unitId = null)
        => ReadRawAsync(ModbusFunctionCode.ReadInputRegisters, start, count, unitId);

    public async Task<short[]> ReadInputRegistersAsync(int start, int count, bool littleEndian = false, byte? unitId = null)
    {
        Memory<byte> memory = await ReadInputRegistersRawAsync(start, count, unitId);
        return ModbusHelper.CreateShortArray(memory, count, littleEndian);
    }

    private async Task SendWriteRequestAsync(ModbusFunctionCode modbusFunctionCode, int frameLen, byte? unitId = null)
    {
        byte uId = unitId ?? DefaultUnitId;
        ushort tid = TransactionId++;
        byte[] sendBytes = _writeBuffer;
        sendBytes[0] = (byte)(tid >> 8);
        sendBytes[1] = (byte)tid;
        sendBytes[2] = 0;
        sendBytes[3] = 0;
        sendBytes[4] = (byte)((frameLen - 6) >> 8);
        sendBytes[5] = (byte)(frameLen - 6);
        sendBytes[6] = uId;
        var socket = Socket;
        while (ClearReceiveBufferEachTime && socket.Available > 0)
            socket.Receive(_readBuffer, 0, Math.Min(_readBuffer.Length, socket.Available), SocketFlags.None);
        using (CancellationTokenSource writeCts = new(SendTimeout))
        {
            int sendLen = 0, len = 0;
            do
            {
                len = await socket.SendAsync(sendBytes.AsMemory(sendLen, frameLen - sendLen), writeCts.Token);
                if (len == 0)
                {
                    socket.Close();
                    throw new Exception("Connection disconnected");
                }
                sendLen += len;
            }
            while (sendLen < frameLen);
        }
        int expectedRecvLen = modbusFunctionCode == ModbusFunctionCode.MaskWriteRegister ? 14 : 12;
        byte[] recvBuffer = _readBuffer;
        int recvLen = 0, l;
        while (true)
        {
            if (recvLen >= expectedRecvLen)
                throw new Exception($"received bytes length enough,but unexpected:{BitConverter.ToString(recvBuffer, 0, recvLen)}");
            using CancellationTokenSource readCts = new(ReceiveTimeout);
            l = await socket.ReceiveAsync(recvBuffer.AsMemory(recvLen), readCts.Token);
            if (l == 0)
            {
                socket.Close();
                throw new Exception("Connection disconnected");
            }
            recvLen += l;
            bool detectResult = ModbusHelper.DetectTcpRecv(tid, uId, modbusFunctionCode, expectedRecvLen, recvBuffer.AsSpan(0, recvLen));
            if (detectResult)
            {
                byte recvFc = recvBuffer[7];
                if (recvFc == (byte)modbusFunctionCode)
                {
                    if (CheckWriteResponseStrictly && !recvBuffer.AsSpan(0, expectedRecvLen).SequenceEqual(sendBytes.AsSpan(0, expectedRecvLen)))
                        throw new Exception($"Write response mismatch, send:{BitConverter.ToString(sendBytes, 0, frameLen)}, recv:{BitConverter.ToString(recvBuffer, 0, recvLen)}");
                    return;
                }
                else if (recvFc == (byte)modbusFunctionCode + 0x80)
                {
                    byte exceptionCode = recvBuffer[8];
                    ModbusExceptionCode modbusExceptionCode = (ModbusExceptionCode)exceptionCode;
                    throw new Exception($"ModbusExceptionCode is {exceptionCode},{modbusExceptionCode}");
                }
                else
                    throw new Exception("Internal error");
            }
        }
    }

    public Task WriteSingleCoilAsync(int coilAddr, bool coil, byte? unitId = null)
    {
        ModbusHelper.EncodeWriteSingleCoilPdu(_writeBuffer.AsSpan(7, 5), coilAddr, coil);
        return SendWriteRequestAsync(ModbusFunctionCode.WriteSingleCoil, 12, unitId);
    }

    public Task WriteSingleRegisterAsync(int registerAddr, short value, byte? unitId = null)
    {
        ModbusHelper.EncodeWriteSingleRegisterPdu(_writeBuffer.AsSpan(7, 5), registerAddr, value);
        return SendWriteRequestAsync(ModbusFunctionCode.WriteSingleRegister, 12, unitId);
    }

    public Task WriteMultipleCoilsAsync(int writeAddr, ReadOnlySpan<byte> coils, int coilLen, byte? unitId = null)
    {
        ModbusHelper.EncodeWriteMultipleCoilsPdu(_writeBuffer.AsSpan(7), writeAddr, coils, coilLen);
        int byteLen = (coilLen + 7) / 8;
        int frameLen = byteLen + 13;
        return SendWriteRequestAsync(ModbusFunctionCode.WriteMultipleCoils, frameLen, unitId);
    }

    public Task WriteMultipleCoilsAsync(int writeAddr, bool[] coils, byte? unitId = null)
    {
        ModbusHelper.EncodeWriteMultipleCoilsPdu(_writeBuffer.AsSpan(7), writeAddr, coils);
        int byteLen = (coils.Length + 7) / 8;
        int frameLen = byteLen + 13;
        return SendWriteRequestAsync(ModbusFunctionCode.WriteMultipleCoils, frameLen, unitId);
    }

    public Task WriteMultipleRegistersAsync(int writeAddr, ReadOnlySpan<byte> registers, byte? unitId = null)
    {
        ModbusHelper.EncodeWriteMultipleRegistersPdu(_writeBuffer.AsSpan(7), writeAddr, registers);
        int frameLen = registers.Length + 13;
        return SendWriteRequestAsync(ModbusFunctionCode.WriteMultipleRegisters, frameLen, unitId);
    }

    public Task WriteMultipleRegistersAsync(int writeAddr, ReadOnlySpan<short> registers, bool littleEndian = false, byte? unitId = null)
    {
        ModbusHelper.EncodeWriteMultipleRegistersPdu(_writeBuffer.AsSpan(7), writeAddr, registers, littleEndian);
        int frameLen = registers.Length * 2 + 13;
        return SendWriteRequestAsync(ModbusFunctionCode.WriteMultipleRegisters, frameLen, unitId);
    }

    public Task WriteMultipleRegistersAsync<T>(int writeAddr, ReadOnlySpan<T> registers, byte? unitId = null) where T : unmanaged
    {
        ModbusHelper.EncodeWriteMultipleRegistersPdu(_writeBuffer.AsSpan(7), writeAddr, registers);
        int frameLen = MemoryMarshal.AsBytes(registers).Length + 13;
        return SendWriteRequestAsync(ModbusFunctionCode.WriteMultipleRegisters, frameLen, unitId);
    }

    private async Task<Memory<byte>> SendReadWriteMultipleRegistersAsync(int readCount, int frameLen, byte? unitId = null)
    {
        byte uId = unitId ?? DefaultUnitId;
        ushort tid = TransactionId++;
        byte[] sendBytes = _writeBuffer;
        sendBytes[0] = (byte)(tid >> 8);
        sendBytes[1] = (byte)tid;
        sendBytes[2] = 0;
        sendBytes[3] = 0;
        sendBytes[4] = (byte)((frameLen - 6) >> 8);
        sendBytes[5] = (byte)(frameLen - 6);
        sendBytes[6] = uId;
        var socket = Socket;
        while (ClearReceiveBufferEachTime && socket.Available > 0)
            socket.Receive(_readBuffer, 0, Math.Min(_readBuffer.Length, socket.Available), SocketFlags.None);
        using (CancellationTokenSource writeCts = new(SendTimeout))
        {
            int sendLen = 0, len = 0;
            do
            {
                len = await socket.SendAsync(sendBytes.AsMemory(sendLen, frameLen - sendLen), writeCts.Token);
                if (len == 0)
                {
                    socket.Close();
                    throw new Exception("Connection disconnected");
                }
                sendLen += len;
            }
            while (sendLen < frameLen);
        }
        int expectedByteLen = readCount * 2;
        int expectedRecvLen = expectedByteLen + 9;
        byte[] recvBuffer = _readBuffer;
        int recvLen = 0, l;
        while (true)
        {
            if (recvLen >= expectedRecvLen)
                throw new Exception($"received bytes length enough,but unexpected:{BitConverter.ToString(recvBuffer, 0, recvLen)}");
            using CancellationTokenSource readCts = new(ReceiveTimeout);
            l = await socket.ReceiveAsync(recvBuffer.AsMemory(recvLen), readCts.Token);
            if (l == 0)
            {
                socket.Close();
                throw new Exception("Connection disconnected");
            }
            recvLen += l;
            bool detectResult = ModbusHelper.DetectTcpRecv(tid, uId, ModbusFunctionCode.ReadWriteMultipleRegisters, expectedRecvLen, recvBuffer.AsSpan(0, recvLen));
            if (detectResult)
            {
                byte recvFc = recvBuffer[7];
                if (recvFc == (byte)ModbusFunctionCode.ReadWriteMultipleRegisters)
                    return recvBuffer.AsMemory(9, expectedByteLen);
                else if (recvFc == (byte)ModbusFunctionCode.ReadWriteMultipleRegisters + 0x80)
                {
                    byte exceptionCode = recvBuffer[8];
                    ModbusExceptionCode modbusExceptionCode = (ModbusExceptionCode)exceptionCode;
                    throw new Exception($"ModbusExceptionCode is {exceptionCode},{modbusExceptionCode}");
                }
                else
                    throw new Exception("Internal error");
            }
        }
    }

    public Task<Memory<byte>> ReadWriteMultipleRegistersRawAsync(int readAddr, int readCount, int writeAddr, ReadOnlySpan<byte> registers, byte? unitId = null)
    {
        ModbusHelper.EncodeReadWriteMultipleRegistersPdu(_writeBuffer.AsSpan(7), readAddr, readCount, writeAddr, registers);
        int frameLen = registers.Length + 17;
        return SendReadWriteMultipleRegistersAsync(readCount, frameLen, unitId);
    }

    public Task<short[]> ReadWriteMultipleRegistersAsync(int readAddr, int readCount, int writeAddr, ReadOnlySpan<short> registers, bool littleEndian = false, byte? unitId = null)
    {
        ModbusHelper.EncodeReadWriteMultipleRegistersPdu(_writeBuffer.AsSpan(7), readAddr, readCount, writeAddr, registers, littleEndian);
        int frameLen = registers.Length * 2 + 17;
        Task<Memory<byte>> task = SendReadWriteMultipleRegistersAsync(readCount, frameLen, unitId);
        return CreateShortArrayAsync(task, readCount, littleEndian);
    }

    public Task MaskWriteRegisterAsync(int writeAddr, short andMask, short orMask, byte? unitId = null)
    {
        ModbusHelper.EncodeMaskWriteRegisterPdu(_writeBuffer.AsSpan(7, 7), writeAddr, andMask, orMask);
        return SendWriteRequestAsync(ModbusFunctionCode.MaskWriteRegister, 14, unitId);
    }

    private static async Task<short[]> CreateShortArrayAsync(Task<Memory<byte>> task, int count, bool littleEndian)
    {
        Memory<byte> memory = await task;
        return ModbusHelper.CreateShortArray(memory, count, littleEndian);
    }
}
