using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Cms.Api.Common.Attributes;
using Umbraco.Cms.Api.Common.Filters;
using Umbraco.Cms.Web.Common.Authorization;
using Umbraco.Cms.Web.Common.Routing;

namespace Umbraco.Community.Dictionary.ImportExport.Controllers
{
    /// <summary>
    /// Base for the package's Management API controllers. Access needs the same policy as Umbraco's
    /// own dictionary endpoints (access to the dictionary tree in the Translation section).
    /// </summary>
    [ApiController]
    [BackOfficeRoute("umbracocommunitydictionaryimportexport/api/v{version:apiVersion}")]
    [Authorize(Policy = AuthorizationPolicies.TreeAccessDictionary)]
    [MapToApi(Constants.ApiName)]
    [JsonOptionsName(Umbraco.Cms.Core.Constants.JsonOptionsNames.BackOffice)]
    public class UmbracoCommunityDictionaryImportExportApiControllerBase : ControllerBase
    {
    }
}
