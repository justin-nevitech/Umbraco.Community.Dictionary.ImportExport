using Asp.Versioning;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Core.Services;
using Umbraco.Community.Dictionary.ImportExport.Models;
using Umbraco.Community.Dictionary.ImportExport.Services;
using Umbraco.Community.Dictionary.ImportExport.ViewModels;

namespace Umbraco.Community.Dictionary.ImportExport.Controllers
{
    [ApiVersion("1.0")]
    [ApiExplorerSettings(GroupName = "Dictionary Import/Export")]
    public class DictionaryImportExportController : UmbracoCommunityDictionaryImportExportApiControllerBase
    {
        // Room for the multipart boundaries and the option fields on top of the file itself.
        private const long MaxRequestBytes = Constants.MaxFileSizeBytes + (64 * 1024);

        private readonly IDictionaryCsvExporter _exporter;
        private readonly IDictionaryCsvParser _parser;
        private readonly IDictionaryImportPlanner _planner;
        private readonly IDictionaryImportApplier _applier;
        private readonly ILanguageService _languageService;
        private readonly IBackOfficeSecurityAccessor _backOfficeSecurityAccessor;

        public DictionaryImportExportController(
            IDictionaryCsvExporter exporter,
            IDictionaryCsvParser parser,
            IDictionaryImportPlanner planner,
            IDictionaryImportApplier applier,
            ILanguageService languageService,
            IBackOfficeSecurityAccessor backOfficeSecurityAccessor)
        {
            _exporter = exporter;
            _parser = parser;
            _planner = planner;
            _applier = applier;
            _languageService = languageService;
            _backOfficeSecurityAccessor = backOfficeSecurityAccessor;
        }

        /// <summary>Downloads every dictionary item as CSV.</summary>
        [HttpGet("export")]
        [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "text/csv")]
        public async Task<IActionResult> Export(CancellationToken cancellationToken)
        {
            using var stream = new MemoryStream();
            await _exporter.ExportAsync(stream, cancellationToken);
            var fileName = $"dictionary-{DateTime.Now:yyyy-MM-dd}.csv";
            return File(stream.ToArray(), "text/csv", fileName);
        }

        /// <summary>The site's languages, in CSV column order (default first).</summary>
        [HttpGet("languages")]
        [ProducesResponseType(typeof(IEnumerable<LanguageResponseModel>), StatusCodes.Status200OK)]
        public async Task<IActionResult> Languages()
        {
            var languages = (await _languageService.GetAllAsync()).ToList();
            var order = DictionaryCsvExporter.OrderLanguages(languages);
            var models = order
                .Select(iso => languages.First(l => l.IsoCode == iso))
                .Select(l => new LanguageResponseModel { IsoCode = l.IsoCode, Name = l.CultureName, IsDefault = l.IsDefault })
                .ToList();

            return Ok(models);
        }

        /// <summary>
        /// Parses a CSV file and returns what importing it would change. Nothing is saved.
        /// </summary>
        [HttpPost("analyse")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(MaxRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
        [ProducesResponseType(typeof(AnalyseResponseModel), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(AnalyseErrorResponseModel), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> Analyse([FromForm] AnalyseRequestModel request, CancellationToken cancellationToken)
        {
            var file = request.File;
            if (file is null || file.Length == 0)
            {
                return FileError(DictionaryCsvErrorCode.NoFile, "Choose a CSV file to upload.");
            }

            if (!string.Equals(Path.GetExtension(file.FileName), ".csv", StringComparison.OrdinalIgnoreCase))
            {
                return FileError(DictionaryCsvErrorCode.InvalidFileType, "Only .csv files can be imported.");
            }

            if (file.Length > Constants.MaxFileSizeBytes)
            {
                return FileError(DictionaryCsvErrorCode.FileTooLarge, $"The file is larger than the {Constants.MaxFileSizeBytes / (1024 * 1024)} MB limit.");
            }

            var isoCodes = (await _languageService.GetAllAsync()).Select(l => l.IsoCode).ToList();

            DictionaryCsvParseResult parsed;
            await using (var stream = file.OpenReadStream())
            {
                parsed = await _parser.ParseAsync(stream, isoCodes, cancellationToken);
            }

            if (!parsed.Success)
            {
                return BadRequest(new AnalyseErrorResponseModel { CsvErrors = parsed.Errors });
            }

            var plan = await _planner.PlanAsync(
                parsed.Document!,
                new DictionaryImportOptions { DeleteMissing = request.DeleteMissing, BlankClears = request.BlankClears },
                cancellationToken);

            return Ok(new AnalyseResponseModel { Summary = DictionaryImportSummaryModel.From(plan), Items = plan.Items });
        }

        /// <summary>
        /// Saves a group of planned changes, each on its own, and returns each item's outcome.
        /// Send the plan's actionable items in plan order, in groups of up to <see cref="Constants.MaxApplyBatchSize"/>.
        /// </summary>
        [HttpPost("apply")]
        [ProducesResponseType(typeof(ApplyResponseModel), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> Apply([FromBody] ApplyRequestModel request, CancellationToken cancellationToken)
        {
            if (request.Items.Count == 0 || request.Items.Count > Constants.MaxApplyBatchSize)
            {
                return Problem(
                    title: "Invalid batch size",
                    detail: $"Send between 1 and {Constants.MaxApplyBatchSize} items per request.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            if (_backOfficeSecurityAccessor.BackOfficeSecurity?.CurrentUser?.Key is not Guid userKey)
            {
                return Unauthorized();
            }

            var results = await _applier.ApplyAsync(request.Items, userKey, cancellationToken);
            return Ok(new ApplyResponseModel { Results = results });
        }

        private BadRequestObjectResult FileError(DictionaryCsvErrorCode code, string message) =>
            BadRequest(new AnalyseErrorResponseModel { CsvErrors = [new DictionaryCsvError { Code = code, Message = message }] });
    }
}
