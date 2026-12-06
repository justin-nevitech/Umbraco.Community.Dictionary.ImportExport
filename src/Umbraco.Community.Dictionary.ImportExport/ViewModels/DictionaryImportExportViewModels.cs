using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Community.Dictionary.ImportExport.Models;

namespace Umbraco.Community.Dictionary.ImportExport.ViewModels
{
    public class LanguageResponseModel
    {
        public required string IsoCode { get; init; }

        public required string Name { get; init; }

        public required bool IsDefault { get; init; }
    }

    public class AnalyseRequestModel
    {
        /// <summary>The CSV file.</summary>
        public IFormFile? File { get; set; }

        public bool DeleteMissing { get; set; }

        public bool BlankClears { get; set; }
    }

    public class AnalyseResponseModel
    {
        public required DictionaryImportSummaryModel Summary { get; init; }

        /// <summary>Every item, in the order the actionable ones must be applied.</summary>
        public required IReadOnlyList<DictionaryImportPlanItem> Items { get; init; }
    }

    /// <summary>
    /// Why a file was rejected before anything was analysed. A ProblemDetails, so the back office's
    /// HTTP client passes it through intact (it replaces other error bodies with a generic one).
    /// </summary>
    public class AnalyseErrorResponseModel : ProblemDetails
    {
        public AnalyseErrorResponseModel()
        {
            Type = "Error";
            Title = "The file can't be imported";
            Status = StatusCodes.Status400BadRequest;
        }

        public required IReadOnlyList<DictionaryCsvError> CsvErrors { get; init; }
    }

    public class DictionaryImportSummaryModel
    {
        public int Add { get; init; }

        public int Update { get; init; }

        public int Move { get; init; }

        public int Unchanged { get; init; }

        public int Delete { get; init; }

        public int Skipped { get; init; }

        public int Error { get; init; }

        public static DictionaryImportSummaryModel From(DictionaryImportPlan plan) => new()
        {
            Add = plan.Count(DictionaryImportAction.Add),
            Update = plan.Count(DictionaryImportAction.Update),
            Move = plan.Count(DictionaryImportAction.Move),
            Unchanged = plan.Count(DictionaryImportAction.Unchanged),
            Delete = plan.Count(DictionaryImportAction.Delete),
            Skipped = plan.Count(DictionaryImportAction.Skipped),
            Error = plan.Count(DictionaryImportAction.Error),
        };
    }

    public class ApplyRequestModel
    {
        /// <summary>Planned changes, in plan order.</summary>
        public required IReadOnlyList<DictionaryImportApplyItem> Items { get; init; }
    }

    public class ApplyResponseModel
    {
        /// <summary>One result per requested item, in the same order.</summary>
        public required IReadOnlyList<DictionaryImportApplyResult> Results { get; init; }
    }
}
