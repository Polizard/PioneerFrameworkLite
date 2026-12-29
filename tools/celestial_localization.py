"""Language checks keep Keyed and each DefInjected type in separate namespaces.

Locales under each package's ``Languages/`` directory are discovered dynamically
and validated against the canonical ``English`` baseline so adding a new locale
requires no changes to this script.
"""
import re
import xml.etree.ElementTree as ET
from pathlib import Path

BASE_LANGUAGE = 'English'
REQUIRED_LANGUAGES = ('English', 'ChineseSimplified')
PLACEHOLDER_RE = re.compile(r'\{([a-zA-Z_0-9]+)(?:[^{}]*)\}')


def discover_languages(folder):
    """Return sorted locale directory names under ``folder``."""
    folder = Path(folder)
    if not folder.exists():
        return []
    return sorted(
        entry.name for entry in folder.iterdir()
        if entry.is_dir() and not entry.name.startswith('.')
    )


def validate_package_languages(packages, known_definitions=None):
    errors = []
    for package in packages:
        folder = Path(package) / 'Languages'
        if folder.exists():
            errors.extend(str(package) + ': ' + error for error in validate_languages(folder, known_definitions))
    return errors


def validate_languages(folder, known_definitions=None):
    folder = Path(folder)
    errors = []
    discovered = discover_languages(folder)
    languages = sorted(set(REQUIRED_LANGUAGES) | set(discovered))
    translations = {language: {} for language in languages}
    for language, entries in translations.items():
        language_root = folder / language
        if not language_root.exists():
            errors.append('MissingLanguage: ' + language)
            continue
        for path in sorted(language_root.rglob('*.xml')):
            relative = path.relative_to(language_root)
            if relative.parts[0] == 'Keyed':
                scope = 'Keyed'
            elif len(relative.parts) >= 3 and relative.parts[0] == 'DefInjected':
                scope = 'DefInjected/' + relative.parts[1]
            else:
                continue
            try:
                document = ET.parse(path).getroot()
            except ET.ParseError as error:
                errors.append(str(path) + ': ' + str(error))
                continue
            if document.tag != 'LanguageData':
                errors.append(str(path) + ': InvalidLanguageRoot')
            for node in document:
                key = scope + ':' + node.tag
                if key in entries:
                    errors.append(str(path) + ': DuplicateTranslation: ' + key)
                if node.text is None:
                    errors.append(str(path) + ': EmptyTranslation: ' + key)
                if scope.startswith('DefInjected/') and known_definitions is not None and node.tag.split('.', 1)[0] not in known_definitions:
                    errors.append(str(path) + ': MissingTranslatedDefinition: ' + node.tag)
                entries[key] = node.text or ''

    baseline = translations.get(BASE_LANGUAGE, {})
    for language in languages:
        if language == BASE_LANGUAGE:
            continue
        target = translations[language]
        if baseline.keys() != target.keys():
            diff = ', '.join(sorted(baseline.keys() ^ target.keys()))
            prefix = 'TranslationKeyMismatch' if language in REQUIRED_LANGUAGES else f'TranslationKeyMismatch({language})'
            errors.append(prefix + ': ' + diff)
        for key in baseline.keys() & target.keys():
            if set(PLACEHOLDER_RE.findall(baseline[key])) != set(PLACEHOLDER_RE.findall(target[key])):
                prefix = 'TranslationPlaceholderMismatch' if language in REQUIRED_LANGUAGES else f'TranslationPlaceholderMismatch({language})'
                errors.append(prefix + ': ' + key)
    return errors
