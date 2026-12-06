"""
Generates the sample CSV files in this folder.

baseline.csv is the dictionary the test sites are seeded with (see TestSiteSeeder in the Playwright
project): Clean starter kit's items translated into French and German, plus test items covering
hierarchy, multi-line values, commas, quotes, accents, emoji and empty translations. It is written
exactly as the package's export writes it (UTF-8 with BOM, CRLF, columns Key, Parent, default language,
then the others by ISO code, rows parent before children with siblings by key), so a seeded site's
export matches it byte for byte.

The other files are variations on it for manual and automated testing.

Run: python samples/generate_samples.py
"""

import os

HERE = os.path.dirname(os.path.abspath(__file__))
LANGUAGES = ["en-US", "de-DE", "fr-FR"]  # export order: default first, then by ISO code

# (key, parent, en-US, de-DE, fr-FR)
CLEAN = [
    ("Article.By", None, "by", "von", "par"),
    ("Article.On", None, "on", "am", "le"),
    ("Article.Posted", None, "Posted", "Veröffentlicht", "Publié"),
    ("ArticleList.ViewAll", None, "View all posts", "Alle Beiträge anzeigen", "Voir tous les articles"),
    ("Author.ReadMore", None, "Read More", "Weiterlesen", "Lire la suite"),
    ("ContactForm.Email", None, "Email Address", "E-Mail-Adresse", "Adresse e-mail"),
    ("ContactForm.Message", None, "Message", "Nachricht", "Message"),
    ("ContactForm.Name", None, "Name", "Name", "Nom"),
    ("ContactForm.Send", None, "Send", "Senden", "Envoyer"),
    ("Footer.CopyrightStatement", None, "Clean Starter Kit", "Clean Starter Kit", "Clean Starter Kit"),
    ("Footer.CopyrightTitle", None, "Copyright", "Urheberrecht", "Droits d'auteur"),
    ("Navigation.MenuTitle", None, "Menu", "Menü", "Menu"),
    ("Navigation.SiteName", None, "Clean Starter Kit", "Clean Starter Kit", "Clean Starter Kit"),
    ("Paging.Next", None, "Next", "Weiter", "Suivant"),
    ("Paging.Of", None, "of", "von", "sur"),
    ("Paging.Page", None, "Page", "Seite", "Page"),
    ("Paging.Previous", None, "Prev", "Zurück", "Préc."),
    ("Search.Placeholder", None, "Search...", "Suchen...", "Rechercher..."),
    (
        "Search.Results",
        None,
        "<p>We found <strong>{0}</strong> results when searching for <strong>{1}</strong></p>",
        "<p>Wir haben <strong>{0}</strong> Ergebnisse für <strong>{1}</strong> gefunden</p>",
        "<p>Nous avons trouvé <strong>{0}</strong> résultats pour <strong>{1}</strong></p>",
    ),
    ("Search.SearchButton", None, "Search", "Suchen", "Rechercher"),
]

TEST = [
    # Three-level hierarchy.
    ("Shop", None, "Shop", "Shop", "Boutique"),
    ("Shop.Cart", "Shop", "Cart", "Warenkorb", "Panier"),
    ("Shop.Cart.Checkout", "Shop.Cart", "Checkout", "Zur Kasse", "Commander"),
    ("Shop.Cart.Empty", "Shop.Cart", "Your cart is empty.", "Ihr Warenkorb ist leer.", "Votre panier est vide."),
    ("Shop.Cart.Total", "Shop.Cart", "Total: {0}", "Gesamt: {0}", "Total : {0}"),
    ("Shop.Product", "Shop", "Product", "Produkt", "Produit"),
    ("Shop.Product.AddToBasket", "Shop.Product", "Add to basket", "In den Warenkorb", "Ajouter au panier"),
    ("Shop.Product.OutOfStock", "Shop.Product", "Out of stock", "Nicht vorrätig", "En rupture de stock"),
    ("Account", None, "Account", "Konto", "Compte"),
    ("Account.Login", "Account", "Log in", "Anmelden", "Connexion"),
    ("Account.Login.Button", "Account.Login", "Log in", "Anmelden", "Se connecter"),
    ("Account.Login.Forgot", "Account.Login", "Forgotten your password?", "Passwort vergessen?", "Mot de passe oublié ?"),
    ("Account.Login.Title", "Account.Login", "Welcome back", "Willkommen zurück", "Bon retour"),
    ("Account.Register", "Account", "Register", "Registrieren", "S'inscrire"),
    ("Account.Register.Button", "Account.Register", "Create account", "Konto erstellen", "Créer un compte"),
    ("Account.Register.Title", "Account.Register", "Create an account", "Ein Konto erstellen", "Créer un compte"),
    ("Forms", None, "Forms", "Formulare", "Formulaires"),
    ("Forms.Validation", "Forms", "Validation", "Validierung", "Validation"),
    ("Forms.Validation.Email", "Forms.Validation", "Enter a valid email address", "Geben Sie eine gültige E-Mail-Adresse ein", "Saisissez une adresse e-mail valide"),
    ("Forms.Validation.MaxLength", "Forms.Validation", "Use {0} characters or fewer", "Verwenden Sie höchstens {0} Zeichen", "Utilisez {0} caractères maximum"),
    ("Forms.Validation.Required", "Forms.Validation", "This field is required", "Dieses Feld ist erforderlich", "Ce champ est obligatoire"),
    ("News", None, "News", "Neuigkeiten", "Actualités"),
    ("News.Archive", "News", "Archive", "Archiv", "Archives"),
    ("News.Latest", "News", "Latest news", "Neueste Nachrichten", "Dernières nouvelles"),
    # Awkward values.
    ("Test", None, "Test values", "Testwerte", "Valeurs de test"),
    ("Test.Accents", "Test", "Café crème brûlée", "Größe, Übung, Straße", "Crème brûlée à la française"),
    ("Test.Comma", "Test", "Hello, world", "Hallo, Welt", "Bonjour, le monde"),
    ("Test.Emoji", "Test", "🎉 Party time 🚀", "🎉 Partyzeit 🚀", "🎉 C'est la fête 🚀"),
    ("Test.Empty", "Test", "", "", ""),
    ("Test.EnglishOnly", "Test", "Only in English", "", ""),
    ("Test.Formula", "Test", "=SUM(A1:A2)", "=SUMME(A1:A2)", "=SOMME(A1:A2)"),
    ("Test.FrenchOnly", "Test", "", "", "Seulement en français"),
    ("Test.Html", "Test", "<strong>Bold</strong> &amp; <em>italic</em>", "<strong>Fett</strong> &amp; <em>kursiv</em>", "<strong>Gras</strong> &amp; <em>italique</em>"),
    ("Test.LeadingSpace", "Test", "  indented", "  eingerückt", "  indenté"),
    ("Test.MultiLine", "Test", "Line one\nLine two\nLine three", "Zeile eins\nZeile zwei\nZeile drei", "Ligne un\nLigne deux\nLigne trois"),
    ("Test.MultiLineQuoted", "Test", "He said:\n\"Hello, there\"", "Er sagte:\n\"Hallo, du\"", "Il a dit :\n« Bonjour, toi »"),
    ("Test.Quotes", "Test", "She said \"hi\"", "Sie sagte \"hallo\"", "Elle a dit \"salut\""),
    ("Test.Semicolon", "Test", "one; two; three", "eins; zwei; drei", "un ; deux ; trois"),
    ("Test.TrailingSpace", "Test", "trailing ", "nachgestellt ", "à la fin "),
    ("Test.Unicode", "Test", "Ελληνικά, 日本語, עברית", "Ελληνικά, 日本語, עברית", "Ελληνικά, 日本語, עברית"),
]


def field(value):
    """Quote as the export does (CsvQuoting.WhenNeededOrWhitespace)."""
    value = value or ""
    if any(c in value for c in ',"\r\n') or (value and (value[0] in " \t" or value[-1] in " \t")):
        return '"' + value.replace('"', '""') + '"'
    return value


def ordered(rows):
    """Parent before children, siblings by key (ignoring case), like the export."""
    children = {}
    for row in rows:
        children.setdefault(row[1], []).append(row)
    out = []

    def visit(parent):
        for row in sorted(children.get(parent, []), key=lambda r: r[0].upper()):
            out.append(row)
            visit(row[0])

    visit(None)
    assert len(out) == len(rows), "every parent must be in the file"
    return out


def write(name, rows, header=None, bom=True, delimiter=",", newline="\r\n"):
    header = header or ["Key", "Parent", *LANGUAGES]
    lines = [delimiter.join(header)]
    for row in rows:
        lines.append(delimiter.join(field(v) if delimiter == "," else field_semicolon(v) for v in row))
    text = newline.join(lines) + newline
    with open(os.path.join(HERE, name), "w", encoding="utf-8-sig" if bom else "utf-8", newline="") as f:
        f.write(text)


def field_semicolon(value):
    value = value or ""
    if any(c in value for c in ';"\r\n'):
        return '"' + value.replace('"', '""') + '"'
    return value


baseline = ordered(CLEAN + TEST)
write("baseline.csv", baseline)

# Updates: values changed, one blank cell (left unchanged by default), one moved item.
update = [list(r) for r in baseline]
for r in update:
    if r[0] == "Shop.Cart.Checkout":
        r[2] = "Go to checkout"
    if r[0] == "Paging.Previous":
        r[4] = "Précédent"
    if r[0] == "News.Latest":
        r[3] = ""  # blank: unchanged unless "Blank cells clear values" is on
    if r[0] == "Shop.Product.OutOfStock":
        r[1] = "Shop.Cart"  # move
write("update.csv", update)

# New items, including a new branch nested under another new item (deliberately children first).
add_new = baseline + [
    ("Blog.Post.Comments", "Blog.Post", "Comments", "Kommentare", "Commentaires"),
    ("Blog.Post", "Blog", "Post", "Beitrag", "Article"),
    ("Blog", None, "Blog", "Blog", "Blog"),
    ("Shop.Cart.Coupon", "Shop.Cart", "Coupon code", "Gutscheincode", "Code promo"),
]
write("add-new.csv", add_new)

# Same as the baseline with the columns in another order: no changes.
reordered = [[r[3], r[0], r[4], r[1], r[2]] for r in baseline]
write("columns-reordered.csv", reordered, header=["de-DE", "Key", "fr-FR", "Parent", "en-US"])

# Excel in some locales saves with semicolons: no changes.
write("semicolon-delimited.csv", baseline, delimiter=";")

# No BOM: no changes.
write("no-bom.csv", baseline, bom=False)

# Blank cells: with "Blank cells clear values" off nothing changes; on, these translations are cleared.
blank = [list(r) for r in baseline]
for r in blank:
    if r[0] in ("Account.Login.Title", "Test.Comma"):
        r[3] = r[4] = ""
write("blank-cells.csv", blank)

# Rejected files.
write("unknown-language.csv", [r + ("Hola",) for r in baseline[:3]], header=["Key", "Parent", *LANGUAGES, "es-ES"])
write("duplicate-key.csv", baseline[:5] + [baseline[2]])
write("missing-parent.csv", baseline + [("Orphan", "Nowhere", "Orphan", "Waise", "Orphelin"), ("Orphan.Child", "Orphan", "Child", "Kind", "Enfant")])
write("cycle.csv", baseline + [("Loop.A", "Loop.B", "A", "A", "A"), ("Loop.B", "Loop.A", "B", "B", "B")])
with open(os.path.join(HERE, "malformed.csv"), "w", encoding="utf-8-sig", newline="") as f:
    f.write("Key,Parent,en-US,de-DE,fr-FR\r\nShop,,Shop,Shop,Boutique\r\nTest.Quotes,Test,She said \"hi\" now,,\r\n")

# Delete scenario: the Test branch (16 items) and the Account.Register branch (3 items) are missing.
# With "Delete items missing from the CSV" on, those 19 are deleted, deepest first.
delete = [r for r in baseline if not r[0].startswith("Test") and not r[0].startswith("Account.Register")]
write("delete-missing.csv", delete)

print(f"baseline: {len(baseline)} items ({len(CLEAN)} Clean, {len(TEST)} test)")
