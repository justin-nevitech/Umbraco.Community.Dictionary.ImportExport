export const manifests: Array<UmbExtensionManifest> = [
  {
    name: "Dictionary Import/Export Dashboard",
    alias: "Umbraco.Community.Dictionary.ImportExport.Dashboard",
    type: "dashboard",
    js: () => import("./dashboard.element.js"),
    meta: {
      label: "#dictionaryImportExport_dashboardLabel",
      pathname: "dictionary-import-export",
    },
    conditions: [
      {
        alias: "Umb.Condition.SectionAlias",
        match: "Umb.Section.Translation",
      },
    ],
  },
];
