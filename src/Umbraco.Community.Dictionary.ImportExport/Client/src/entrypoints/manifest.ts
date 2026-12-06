export const manifests: Array<UmbExtensionManifest> = [
  {
    name: "Umbraco Community Dictionary Import Export Entrypoint",
    alias: "Umbraco.Community.Dictionary.ImportExport.Entrypoint",
    type: "backofficeEntryPoint",
    js: () => import("./entrypoint.js"),
  },
];
