// SPDX-License-Identifier: BSD-2-Clause

namespace ClassicUO.Game.Managers
{
    internal static class NewLegacySeason
    {
        // New Legacy static art. Zero keeps the standard season mapping.
        public static ushort GetGraphic(Season season, ushort graphic)
        {
            return season switch
            {
                Season.Spring => graphic switch
                {
                    0x0C84 => 0xA681,
                    0x0C86 => 0xA67F,
                    0x0C8B => 0xA680,
                    0x0C9E => 0xA676,
                    0x0CC1 => 0xA682,
                    0x0CCE or 0x0CCF => 0xA677,
                    0x0CD1 or 0x0CD2 => 0xA678,
                    0x0CD4 or 0x0CD5 => 0xA679,
                    0x0CDB or 0x0CDC => 0xA67A,
                    0x0CDE or 0x0CDF => 0xA67B,
                    0x0CE1 or 0x0CE2 => 0xA67C,
                    0x0CE4 or 0x0CE5 => 0xA67D,
                    0x0CE7 or 0x0CE8 => 0xA67E,
                    _ => 0
                },
                Season.Fall => graphic switch
                {
                    0x0C84 => 0xA667,
                    0x0C86 or 0x0C8E => 0xA665,
                    0x0C8B => 0xA666,
                    0x0C9E => 0xA65C,
                    0x0CC1 => 0xA668,
                    0x0CCE or 0x0CCF => 0xA65D,
                    0x0CD1 or 0x0CD2 => 0xA65E,
                    0x0CD4 or 0x0CD5 => 0xA65F,
                    0x0CDB or 0x0CDC => 0xA660,
                    0x0CDE or 0x0CDF => 0xA661,
                    0x0CE1 or 0x0CE2 => 0xA662,
                    0x0CE4 or 0x0CE5 => 0xA663,
                    0x0CE7 or 0x0CE8 => 0xA664,
                    _ => 0
                },
                Season.Winter => graphic switch
                {
                    0x12B5 => 0xA6F3,
                    >= 0x12B6 and <= 0x12BD => (ushort) (0xA6F4 + (graphic - 0x12B6)),
                    0x0DB8 => 0xA602,
                    0x0DB9 => 0xA603,
                    >= 0x0C45 and <= 0x0C4E or 0x0C83 or >= 0x0C85 and <= 0x0C8A or >= 0x0C8C and <= 0x0C8E or >= 0x0CAC and <= 0x0CB6 or 0x0CB9 or 0x0CBA or >= 0x0CC5 and <= 0x0CC7 or >= 0x0D0C and <= 0x0D19 or 0x0D29 or 0x0D2B or 0x0D2D or 0x0D2F => 0x0001,
                    0x0C84 or 0x0C8B => 0x177B,
                    0x0C8F => 0xA600,
                    0x0C90 => 0xA601,
                    0x0C91 => 0xA6FC,
                    0x0C92 => 0xA6FD,
                    0x0C97 or 0x0C98 or 0x0C9B or 0x0C9C or 0x0C9F or 0x0CA2 or 0x0CA3 or 0x0CA6 or 0x0CA7 => 0xA672,
                    0x0C99 or 0x0C9A or 0x0C9D or 0x0CA0 or 0x0CA1 or 0x0CA4 or 0x0CA5 or 0x0CA9 => 0xA674,
                    0x0C9E => 0xA669,
                    0x0CA8 or 0x0CAA => 0x0CAB,
                    0x0CB7 or 0x0CB8 => 0x1B9E,
                    0x0CC1 => 0xA675,
                    0x0CCE or 0x0CCF => 0xA66A,
                    0x0CD1 or 0x0CD2 => 0xA66B,
                    0x0CD4 or 0x0CD5 => 0xA66C,
                    0x0CD7 => 0xA604,
                    0x0CD9 => 0xA605,
                    0x0CDB or 0x0CDC => 0xA66D,
                    0x0CDE or 0x0CDF => 0xA66E,
                    0x0CE1 or 0x0CE2 => 0xA66F,
                    0x0CE4 or 0x0CE5 => 0xA670,
                    0x0CE7 or 0x0CE8 => 0xA671,
                    0x0CE9 => 0x1777,
                    0x0CEA => 0x1778,
                    0x0CF9 or 0x0CFA => 0xA6FE,
                    0x0CFC or 0x0CFD => 0xA6FF,
                    0x0CFF or 0x0D00 => 0xA6F1,
                    0x0D02 or 0x0D03 => 0xA6F2,
                    _ => 0
                },
                _ => 0
            };
        }
    }
}
