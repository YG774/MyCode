using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace ModbusA
{
    public class ModbusHelper
    {
        public static ushort CalculateCRC(Span<byte> span)
        {
            ushort crc = 0xFFFF;

            foreach (var value in span)
            {
                crc ^= value;

                for (int i = 0; i < 8; i++)
                {
                    if ((crc & 0x0001) != 0)
                    {
                        crc >>= 1;
                        //crc多项式 0xA001,低位先行 0x8005，高位先行
                        crc ^= 0xA001;
                    }
                    else
                    {
                        crc >>= 1;
                    }
                }
            }

            return crc;
        }

        public static bool[] CreateBoolArray(Memory<byte> memory, int boolArrayLength)
        {
            if (boolArrayLength <= 0)
                throw new ArgumentException("boolArrayLength can not lte 0", nameof(boolArrayLength));
            int byteLen = (boolArrayLength + 7) / 8;
            if (memory.Length < byteLen)
                throw new ArgumentException("memory Length not engough", nameof(memory));
            Span<byte> span = memory.Span;
            bool[] result = new bool[boolArrayLength];
            for (int i = 0; i < byteLen - 1; i++)
            {
                byte b = span[i];
                int index = i * 8;
                result[index] = (b & 1) != 0;
                result[index + 1] = (b & 2) != 0;
                result[index + 2] = (b & 4) != 0;
                result[index + 3] = (b & 8) != 0;
                result[index + 4] = (b & 16) != 0;
                result[index + 5] = (b & 32) != 0;
                result[index + 6] = (b & 64) != 0;
                result[index + 7] = (b & 128) != 0;
            }
            int remainder = boolArrayLength % 8;
            if (remainder == 0)
                remainder = 8;
            int lastIndex = byteLen - 1;
            byte last = span[lastIndex];
            lastIndex *= 8;
            for (int i = 0; i < remainder; i++)
            {
                result[lastIndex + i] = (last & 1 << i) != 0;
            }
            return result;
        }

        public static short[] CreateShortArray(Memory<byte> memory, int shortArrayLength, bool littleEndian = false)
        {
            if (shortArrayLength <= 0)
                throw new ArgumentException("shortArrayLength can not lte 0", nameof(shortArrayLength));
            int byteLen = shortArrayLength * 2;
            if (memory.Length < byteLen)
                throw new ArgumentException("memory Length not enough", nameof(memory));
            ReadOnlySpan<byte> span = memory.Span[..byteLen];
            short[] result = new short[shortArrayLength];
            if (littleEndian && BitConverter.IsLittleEndian
                || !littleEndian && !BitConverter.IsLittleEndian)
            {
                MemoryMarshal.Cast<byte, short>(span).CopyTo(result);
            }
            else if (littleEndian)
            {
                for (int i = 0; i < shortArrayLength; i++)
                    result[i] = BinaryPrimitives.ReadInt16LittleEndian(span[(i * 2)..]);
            }
            else
            {
                for (int i = 0; i < shortArrayLength; i++)
                    result[i] = BinaryPrimitives.ReadInt16BigEndian(span[(i * 2)..]);
            }
            return result;
        }

        public static void EncodeReadPdu(Span<byte> buffer, ModbusFunctionCode modbusFunctionCode, int start, int count)
        {
            if (start < 0 || start > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(start));
            if (modbusFunctionCode is ModbusFunctionCode.ReadCoils or ModbusFunctionCode.ReadDiscreteInputs)
            {
                if (count <= 0 || count > 0x7D0) //2000
                    throw new ArgumentOutOfRangeException(nameof(count));
            }
            else if (modbusFunctionCode is ModbusFunctionCode.ReadHoldingRegisters or ModbusFunctionCode.ReadInputRegisters)
            {
                if (count <= 0 || count > 0x7D) //125
                    throw new ArgumentOutOfRangeException(nameof(count));
            }
            else
                throw new NotSupportedException($"not correct readData modbusFunctionCode {modbusFunctionCode}");
            if (buffer.Length < 5)
                throw new ArgumentException("buffer length not enough", nameof(buffer));
            buffer[0] = (byte)modbusFunctionCode;
            buffer[1] = (byte)(start >> 8);
            buffer[2] = (byte)(start & 0xFF);
            buffer[3] = (byte)(count >> 8);
            buffer[4] = (byte)(count & 0xFF);
        }

        public static void EncodeReadCoilsPdu(Span<byte> buffer, int readAddr, int count)
            => EncodeReadPdu(buffer, ModbusFunctionCode.ReadCoils, readAddr, count);

        public static void EncodeReadDiscreteInputsPdu(Span<byte> buffer, int readAddr, int count)
            => EncodeReadPdu(buffer, ModbusFunctionCode.ReadDiscreteInputs, readAddr, count);

        public static void EncodeReadHoldingRegistersPdu(Span<byte> buffer, int readAddr, int count)
            => EncodeReadPdu(buffer, ModbusFunctionCode.ReadHoldingRegisters, readAddr, count);

        public static void EncodeReadInputRegistersPdu(Span<byte> buffer, int readAddr, int count)
            => EncodeReadPdu(buffer, ModbusFunctionCode.ReadInputRegisters, readAddr, count);

        public static void EncodeWriteSingleCoilPdu(Span<byte> buffer, int writeAddr, bool value)
        {
            if (buffer.Length < 5)
                throw new ArgumentException("length not enough");
            if (writeAddr < 0 || writeAddr > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(writeAddr));
            buffer[0] = (byte)ModbusFunctionCode.WriteSingleCoil;
            buffer[1] = (byte)(writeAddr >> 8);
            buffer[2] = (byte)writeAddr;
            if (value)
            {
                buffer[3] = 0xFF;
                buffer[4] = 0;
            }
            else
            {
                buffer[3] = 0;
                buffer[4] = 0;
            }
        }

        public static void EncodeWriteSingleRegisterPdu(Span<byte> buffer, int writeAddr, short value)
        {
            if (buffer.Length < 5)
                throw new ArgumentException("length not enough", nameof(buffer));
            if (writeAddr < 0 || writeAddr > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(writeAddr));
            buffer[0] = (byte)ModbusFunctionCode.WriteSingleRegister;
            buffer[1] = (byte)(writeAddr >> 8);
            buffer[2] = (byte)writeAddr;
            buffer[3] = (byte)(value >> 8);
            buffer[4] = (byte)value;
        }

        public static void EncodeWriteMultipleCoilsPdu(Span<byte> buffer, int writeAddr, ReadOnlySpan<byte> coils, int coilLen)
        {
            if (writeAddr < 0 || writeAddr > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(writeAddr));
            if (coilLen <= 0)
                throw new ArgumentException("coilLen length can not less than zero", nameof(coils));
            int byteLen = (coilLen + 7) / 8;
            if (byteLen > 246)  // 246 * 8 = 1968 (0x7B0)
                throw new ArgumentException("coilLen length exceeds limit", nameof(coils));
            if (coils.Length < byteLen)
                throw new ArgumentException($"coils length not enough coilLen({coilLen})", nameof(coils));
            if (buffer.Length < byteLen + 6)
                throw new ArgumentException("buffer length not enough", nameof(buffer));
            buffer[0] = (byte)ModbusFunctionCode.WriteMultipleCoils;
            buffer[1] = (byte)(writeAddr >> 8);
            buffer[2] = (byte)writeAddr;
            buffer[3] = (byte)(coilLen >> 8);
            buffer[4] = (byte)coilLen;
            buffer[5] = (byte)byteLen;
            int remainder = coilLen % 8;
            if (remainder == 0)
                coils[..byteLen].CopyTo(buffer[6..]);
            else
            {
                if (byteLen > 1)
                    coils[..(byteLen - 1)].CopyTo(buffer[6..]);
                byte mask = remainder switch
                {
                    1 => 0x01,
                    2 => 0x03,
                    3 => 0x07,
                    4 => 0x0F,
                    5 => 0x1F,
                    6 => 0x3F,
                    7 => 0x7F,
                    _ => 0xFF,
                };
                buffer[5 + byteLen] = (byte)(coils[byteLen - 1] & mask);
            }
        }

        public static void EncodeWriteMultipleCoilsPdu(Span<byte> buffer, int writeAddr, bool[] coils)
        {
            if (writeAddr < 0 || writeAddr > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(writeAddr));
            ArgumentNullException.ThrowIfNull(coils);
            int coilLen = coils.Length;
            if (coilLen == 0)
                throw new ArgumentException("value length can not be zero", nameof(coils));
            int byteLen = (coilLen + 7) / 8;
            if (byteLen > 246)  // 246 * 8 = 1968 (0x7B0)
                throw new ArgumentException("value length exceeds limit", nameof(coils));
            if (buffer.Length < byteLen + 6)
                throw new ArgumentException("buffer length not enough", nameof(buffer));
            buffer[0] = (byte)ModbusFunctionCode.WriteMultipleCoils;
            buffer[1] = (byte)(writeAddr >> 8);
            buffer[2] = (byte)writeAddr;
            buffer[3] = (byte)(coilLen >> 8);
            buffer[4] = (byte)coilLen;
            buffer[5] = (byte)byteLen;
            BoolArrayConvertToBytes(buffer[6..], coils);
        }

        public static void EncodeWriteMultipleRegistersPdu(Span<byte> buffer, int writeAddr, ReadOnlySpan<byte> registers)
        {
            if (writeAddr < 0 || writeAddr > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(writeAddr));
            int byteLen = registers.Length;
            if (byteLen == 0)
                throw new ArgumentException("registers length can not be zero", nameof(registers));
            if (byteLen > 246)
                throw new ArgumentException("registers length exceeds limit", nameof(registers));
            if ((byteLen & 1) != 0)
                throw new ArgumentException("registers length can not be odd number", nameof(registers));
            if (buffer.Length < byteLen + 6)
                throw new ArgumentException("buffer length not enough", nameof(buffer));
            int registerLen = byteLen / 2;
            buffer[0] = (byte)ModbusFunctionCode.WriteMultipleRegisters;
            buffer[1] = (byte)(writeAddr >> 8);
            buffer[2] = (byte)writeAddr;
            buffer[3] = (byte)(registerLen >> 8);
            buffer[4] = (byte)registerLen;
            buffer[5] = (byte)byteLen;
            registers.CopyTo(buffer[6..]);
        }

        public static void EncodeWriteMultipleRegistersPdu(Span<byte> buffer, int writeAddr, ReadOnlySpan<short> registers, bool littleEndian = false)
        {
            ReadOnlySpan<byte> bytes;
            if (littleEndian && BitConverter.IsLittleEndian
                || !littleEndian && !BitConverter.IsLittleEndian)
            {
                bytes = MemoryMarshal.AsBytes(registers);
                EncodeWriteMultipleRegistersPdu(buffer, writeAddr, bytes);
            }
            else
            {
                if (writeAddr < 0 || writeAddr > ushort.MaxValue)
                    throw new ArgumentOutOfRangeException(nameof(writeAddr));
                int byteLen = registers.Length * 2;
                if (byteLen == 0)
                    throw new ArgumentException("registers length can not be zero", nameof(registers));
                if (byteLen > 246)
                    throw new ArgumentException("registers length exceeds limit", nameof(registers));
                if (buffer.Length < byteLen + 6)
                    throw new ArgumentException("buffer length not enough", nameof(buffer));
                int registerLen = byteLen / 2;
                buffer[0] = (byte)ModbusFunctionCode.WriteMultipleRegisters;
                buffer[1] = (byte)(writeAddr >> 8);
                buffer[2] = (byte)writeAddr;
                buffer[3] = (byte)(registerLen >> 8);
                buffer[4] = (byte)registerLen;
                buffer[5] = (byte)byteLen;
                if (littleEndian)
                {
                    for (int i = 0; i < registers.Length; i++)
                        BinaryPrimitives.WriteInt16LittleEndian(buffer[(6 + i * 2)..], registers[i]);
                }
                else
                {
                    for (int i = 0; i < registers.Length; i++)
                        BinaryPrimitives.WriteInt16BigEndian(buffer[(6 + i * 2)..], registers[i]);
                }
            }
        }

        public static void EncodeWriteMultipleRegistersPdu<T>(Span<byte> buffer, int writeAddr, ReadOnlySpan<T> registers) where T : unmanaged
        {
            var bytes = MemoryMarshal.AsBytes(registers);
            EncodeWriteMultipleRegistersPdu(buffer, writeAddr, bytes);
        }

        public static void EncodeReadWriteMultipleRegistersPdu(Span<byte> buffer, int readAddr, int readCount, int writeAddr, ReadOnlySpan<byte> registers)
        {
            if (readAddr < 0 || readAddr > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(readAddr));
            if (readCount <= 0 || readCount > 0x7D) //125
                throw new ArgumentOutOfRangeException(nameof(readCount));
            if (writeAddr < 0 || writeAddr > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(writeAddr));
            int byteLen = registers.Length;
            if (byteLen == 0)
                throw new ArgumentException("value length can not be zero", nameof(registers));
            if (byteLen > 242)
                throw new ArgumentException("value length exceeds limit", nameof(registers));
            if ((byteLen & 1) != 0)
                throw new ArgumentException("length can not be odd number", nameof(registers));
            int writeCount = byteLen / 2;
            if (buffer.Length < byteLen + 10)
                throw new ArgumentException("buffer length not enough", nameof(buffer));
            buffer[0] = (byte)ModbusFunctionCode.ReadWriteMultipleRegisters;
            buffer[1] = (byte)(readAddr >> 8);
            buffer[2] = (byte)readAddr;
            buffer[3] = (byte)(readCount >> 8);
            buffer[4] = (byte)readCount;
            buffer[5] = (byte)(writeAddr >> 8);
            buffer[6] = (byte)writeAddr;
            buffer[7] = (byte)(writeCount >> 8);
            buffer[8] = (byte)writeCount;
            buffer[9] = (byte)byteLen;
            registers.CopyTo(buffer[10..]);
        }

        public static void EncodeReadWriteMultipleRegistersPdu(Span<byte> buffer, int readAddr, int readCount, int writeAddr, ReadOnlySpan<short> registers, bool littleEndian = false)
        {
            ReadOnlySpan<byte> bytes;
            if (littleEndian && BitConverter.IsLittleEndian
                || !littleEndian && !BitConverter.IsLittleEndian)
            {
                bytes = MemoryMarshal.AsBytes(registers);
                EncodeReadWriteMultipleRegistersPdu(buffer, readAddr, readCount, writeAddr, bytes);
            }
            else
            {
                if (readAddr < 0 || readAddr > ushort.MaxValue)
                    throw new ArgumentOutOfRangeException(nameof(readAddr));
                if (readCount <= 0 || readCount > 0x7D) //125
                    throw new ArgumentOutOfRangeException(nameof(readCount));
                if (writeAddr < 0 || writeAddr > ushort.MaxValue)
                    throw new ArgumentOutOfRangeException(nameof(writeAddr));
                int byteLen = registers.Length * 2;
                if (byteLen == 0)
                    throw new ArgumentException("value length can not be zero", nameof(registers));
                if (byteLen > 242)
                    throw new ArgumentException("value length exceeds limit", nameof(registers));
                int writeCount = byteLen / 2;
                if (buffer.Length < byteLen + 10)
                    throw new ArgumentException("length not enough", nameof(buffer));
                buffer[0] = (byte)ModbusFunctionCode.ReadWriteMultipleRegisters;
                buffer[1] = (byte)(readAddr >> 8);
                buffer[2] = (byte)readAddr;
                buffer[3] = (byte)(readCount >> 8);
                buffer[4] = (byte)readCount;
                buffer[5] = (byte)(writeAddr >> 8);
                buffer[6] = (byte)writeAddr;
                buffer[7] = (byte)(writeCount >> 8);
                buffer[8] = (byte)writeCount;
                buffer[9] = (byte)byteLen;
                if (littleEndian)
                {
                    for (int i = 0; i < registers.Length; i++)
                        BinaryPrimitives.WriteInt16LittleEndian(buffer[(10 + i * 2)..], registers[i]);
                }
                else
                {
                    for (int i = 0; i < registers.Length; i++)
                        BinaryPrimitives.WriteInt16BigEndian(buffer[(10 + i * 2)..], registers[i]);
                }
            }
        }

        public static void EncodeReadWriteMultipleRegistersPdu<T>(Span<byte> buffer, int readAddr, int readCount, int writeAddr, ReadOnlySpan<T> registers) where T : unmanaged
        {
            var bytes = MemoryMarshal.AsBytes(registers);
            EncodeReadWriteMultipleRegistersPdu(buffer, readAddr, readCount, writeAddr, bytes);
        }

        public static void EncodeMaskWriteRegisterPdu(Span<byte> buffer, int writeAddr, short andMask, short orMask)
        {
            if (writeAddr < 0 || writeAddr > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(writeAddr));
            if (buffer.Length < 7)
                throw new ArgumentException("buffer length not enough", nameof(buffer));
            buffer[0] = (byte)ModbusFunctionCode.MaskWriteRegister;
            buffer[1] = (byte)(writeAddr >> 8);
            buffer[2] = (byte)writeAddr;
            buffer[3] = (byte)(andMask >> 8);
            buffer[4] = (byte)andMask;
            buffer[5] = (byte)(orMask >> 8);
            buffer[6] = (byte)orMask;
        }

        public static void BoolArrayConvertToBytes(Span<byte> bytes, bool[] bools)
        {
            ArgumentNullException.ThrowIfNull(bools);
            int boolLen = bools.Length;
            if (boolLen == 0)
                throw new ArgumentException("length can not be zero", nameof(bools));
            int byteLen = (boolLen + 7) / 8;
            if (bytes.Length < byteLen)
                throw new ArgumentException("length not enough", nameof(bytes));
            int i = 0, j = 0;
            for (; j < byteLen - 1; j++)
            {
                byte b = 0;
                if (bools[i++]) b |= 0x01;
                if (bools[i++]) b |= 0x02;
                if (bools[i++]) b |= 0x04;
                if (bools[i++]) b |= 0x08;
                if (bools[i++]) b |= 0x10;
                if (bools[i++]) b |= 0x20;
                if (bools[i++]) b |= 0x40;
                if (bools[i++]) b |= 0x80;
                bytes[j] = b;
            }
            byte lastByte = 0;
            for (int k = 0; i < boolLen && k < 8; i++, k++)
            {
                if (bools[i]) lastByte |= (byte)(1 << k);
            }
            bytes[j] = lastByte;
        }

        public static bool DetectRecv(byte slaveAddr, ModbusFunctionCode expectedModbusFunctionCode, int expectedLen, Span<byte> bytes)
        {
            int length = bytes.Length;
            if (length < 5)
                return false;
            byte recvSlaveAddr = bytes[0];
            byte recvFc = bytes[1];
            if (recvSlaveAddr != slaveAddr)
                return false;
            if (recvFc < 0x80)
            {
                ModbusFunctionCode modbusFunctionCode = (ModbusFunctionCode)recvFc;
                if (modbusFunctionCode != expectedModbusFunctionCode)
                    return false;
                switch (modbusFunctionCode)
                {
                    // Read methods
                    case ModbusFunctionCode.ReadCoils:
                    case ModbusFunctionCode.ReadDiscreteInputs:
                    case ModbusFunctionCode.ReadHoldingRegisters:
                    case ModbusFunctionCode.ReadInputRegisters:
                    case ModbusFunctionCode.ReadWriteMultipleRegisters:
                        if (bytes[2] + 5 != expectedLen)
                            return false;
                        break;

                    // Write methods
                    case ModbusFunctionCode.WriteSingleCoil:
                    case ModbusFunctionCode.WriteSingleRegister:
                    case ModbusFunctionCode.WriteMultipleCoils:
                    case ModbusFunctionCode.WriteMultipleRegisters:
                        if (expectedLen != 8)
                            return false;
                        break;
                    case ModbusFunctionCode.MaskWriteRegister:
                        if (expectedLen != 10)
                            return false;
                        break;
                    default:
                        return false;
                }
            }
            else
            {
                if (recvFc != (byte)expectedModbusFunctionCode + 0x80)
                    return false;
                expectedLen = 5;
            }
            if (length < expectedLen)
                return false;
            ushort expectedCrc = CalculateCRC(bytes[..(expectedLen - 2)]);
            ushort actualCrc = (ushort)(bytes[expectedLen - 1] << 8 | bytes[expectedLen - 2]);
            if (expectedCrc != actualCrc)
                return false;
            else
                return true;
        }

        public static bool DetectTcpRecv(ushort tid, byte unitId, ModbusFunctionCode expectedModbusFunctionCode, int expectedLen, Span<byte> bytes)
        {
            if (bytes.Length < 9)
                return false;
            ushort recvTid = (ushort)((bytes[0] << 8) | bytes[1]);
            if (recvTid != tid)
                return false;
            if (bytes[2] != 0 || bytes[3] != 0)
                return false;
            int len1 = (bytes[4] << 8) | bytes[5];
            if (bytes.Length < len1 + 6)
                return false;
            if (bytes[6] != unitId)
                return false;
            byte recvFc = bytes[7];
            if (recvFc == (byte)expectedModbusFunctionCode)
            {
                if (len1 + 6 != expectedLen)
                    return false;
                switch (expectedModbusFunctionCode)
                {
                    // Read methods
                    case ModbusFunctionCode.ReadCoils:
                    case ModbusFunctionCode.ReadDiscreteInputs:
                    case ModbusFunctionCode.ReadHoldingRegisters:
                    case ModbusFunctionCode.ReadInputRegisters:
                    case ModbusFunctionCode.ReadWriteMultipleRegisters:
                        if (bytes[8] + 9 != expectedLen)
                            return false;
                        break;

                    // Write methods
                    case ModbusFunctionCode.WriteSingleCoil:
                    case ModbusFunctionCode.WriteSingleRegister:
                    case ModbusFunctionCode.WriteMultipleCoils:
                    case ModbusFunctionCode.WriteMultipleRegisters:
                        if (expectedLen != 12)
                            return false;
                        break;
                    case ModbusFunctionCode.MaskWriteRegister:
                        if (expectedLen != 14)
                            return false;
                        break;
                    default:
                        return false;
                }
            }
            else if (recvFc == (byte)expectedModbusFunctionCode + 0x80)
            {
                if (len1 + 6 != 9)
                    return false;
            }
            else
                return false;
            return true;
        }
    }
}
