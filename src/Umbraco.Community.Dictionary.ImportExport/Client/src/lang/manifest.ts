export const manifests: Array<UmbExtensionManifest> = [
  {
    name: "Dictionary Import/Export English Localisation",
    alias: "Umbraco.Community.Dictionary.ImportExport.Localization.En",
    type: "localization",
    js: () => import("./en.js"),
    meta: {
      culture: "en",
    },
  },
];
