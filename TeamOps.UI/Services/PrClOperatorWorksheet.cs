using System.Collections.Generic;
using System.Linq;
using ClosedXML.Excel;
using TeamOps.Data.Repositories;

namespace TeamOps.UI.Services;

internal static class PrClOperatorWorksheet
{
    public static void Fill(XLWorkbook workbook, IEnumerable<OperatorRepository.DocumentOperator> operators)
    {
        var worksheet = workbook.Worksheet("Operadores");
        var dayRow = 3;
        var nightRow = 3;
        foreach (var op in operators.OrderBy(op => op.NameRomanji))
        {
            if (op.ShiftId == 1)
                worksheet.Cell(dayRow++, 2).Value = op.NameRomanji;
            else if (op.ShiftId == 2)
                worksheet.Cell(nightRow++, 3).Value = op.NameRomanji;
        }
    }
}
