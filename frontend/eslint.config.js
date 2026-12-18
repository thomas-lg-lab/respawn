// @ts-check
const eslint = require('@eslint/js');
const tseslint = require('typescript-eslint');
const angular = require('angular-eslint');

/**
 * Each package may import the *public* surface of the packages below it, and nothing else.
 * Anything absent from a list is an error, so adding an edge is a deliberate edit here.
 */
const MAY_IMPORT = {
  util: [],
  data: [],
  ui: [],
  app: ['ui', 'util', 'data'],
};

/** Packages that hold screens: only these have a `pages/` to protect from their `components/`. */
const HAS_PAGES = ['app'];

const PACKAGES = Object.keys(MAY_IMPORT);

function restrictedImports(pkg, extra = []) {
  const foreign = PACKAGES.filter((p) => p !== pkg && !MAY_IMPORT[pkg].includes(p));
  return {
    '@typescript-eslint/no-restricted-imports': [
      'error',
      {
        patterns: [
          {
            group: [...foreign.map((p) => `@respawn/${p}`), `@respawn/${pkg}`],
            message:
              `packages/${pkg} may import only ${MAY_IMPORT[pkg].join(', ') || 'nothing'}. ` +
              'Its own package is reached through the @' +
              pkg +
              '/ alias, not through its own barrel.',
          },
          {
            group: PACKAGES.filter((p) => p !== pkg).map((p) => `@${p}/*`),
            message:
              "The @x/ aliases are one package's own inside. Another package is reached through " +
              'its @respawn/x barrel, which is what decides what it exposes.',
          },
          {
            regex: `^(\\.\\./)+(${PACKAGES.filter((p) => p !== pkg).join('|')})/src/`,
            message:
              'A relative path into another package walks past its public-api.ts. Import the ' +
              '@respawn/x barrel instead.',
          },
          ...extra,
        ],
      },
    ],
  };
}

/** Pages compose components. The reverse makes the two indistinguishable again. */
const NO_PAGE_FROM_COMPONENT = {
  group: ['**/pages/**', '@*/pages/*'],
  message: 'A component must not import a page; pages compose components, never the reverse.',
};

/** The attributes whose value a person reads or hears, as a selector's regular expression. */
const SPOKEN_ATTRIBUTES =
  '/^(alt|title|label|placeholder|caption|figure|note|hint|error|letter|aria-label|aria-description|aria-placeholder|aria-roledescription|aria-valuetext)$/';

/** A key of the `host` object of a `@Component` or `@Directive`, as a selector; `call` narrows the decorator. */
const hostKey = (call = '') =>
  `Decorator > CallExpression[callee.name=/^(Component|Directive)$/]${call} Property[key.name='host'] > ObjectExpression > Property`;

const NO_TEXT_IN_ATTRIBUTE =
  'No text written in a template: this attribute is read or heard, so its value comes from the translation files.';

module.exports = tseslint.config(
  {
    // Build outputs, generated code and this file are not linted.
    ignores: [
      'dist/**',
      'out-tsc/**',
      '.angular/**',
      'coverage/**',
      'packages/data/src/lib/models/api-types.ts',
      // Not covered by any tsconfig, so the type-aware parser cannot resolve it.
      'eslint.config.js',
    ],
  },
  {
    files: ['**/*.ts'],
    extends: [
      eslint.configs.recommended,
      // Type-aware: floating promises, misused promises and unsafe `any` need the type
      // checker. projectService resolves each file's owning tsconfig.
      ...tseslint.configs.recommendedTypeChecked,
      ...angular.configs.tsRecommended,
    ],
    languageOptions: {
      parserOptions: {
        projectService: true,
        tsconfigRootDir: __dirname,
      },
    },
    processor: angular.processInlineTemplates,
    rules: {
      '@angular-eslint/directive-selector': [
        'error',
        { type: 'attribute', prefix: 'rs', style: 'camelCase' },
      ],
      // One prefix. A component is an element (`rs-card`) or, when it must stay the native
      // element, an attribute on it (`button[rsButton]`).
      '@angular-eslint/component-selector': [
        'error',
        [
          { type: 'element', prefix: 'rs', style: 'kebab-case' },
          { type: 'attribute', prefix: 'rs', style: 'camelCase' },
        ],
      ],
      // OnPush is the default since Angular 22 and is not written out; this rule still asks
      // for it by name. What must not appear is the opt-out, `Eager`.
      '@angular-eslint/prefer-on-push-component-change-detection': 'off',
      'no-restricted-syntax': [
        'error',
        {
          selector:
            "MemberExpression[object.name='ChangeDetectionStrategy'][property.name=/^(Eager|Default)$/]",
          message: 'Components are OnPush, the default: state is a signal, not an eager check.',
        },
        // The template rules on `disabled`, inline styles and handlers, for what a component or a
        // directive binds on its own element through `host`. `disabled` only where the selector
        // names a button: a host on an input or a select may be disabled.
        {
          selector: `${hostKey()}:matches([key.value=/^(style|\\[attr\\.style\\]|on[a-z]+)$/i], [key.name=/^(style|on[a-z]+)$/i])`,
          message:
            'The content security policy refuses an inline style or script: bind [style.x], listen with (event).',
        },
        {
          selector: `${hostKey(":has(Property[key.name='selector'][value.value=/(^|[\\s,])button\\b/])")}[key.value=/^\\[(attr\\.)?disabled\\]$/i]`,
          message:
            'A button that waits is [attr.aria-disabled] with a guard in its handler, never disabled.',
        },
      ],
      // A singleton is a `@Service()`, not an `@Injectable({ providedIn: 'root' })`.
      '@angular-eslint/prefer-service-decorator': 'error',
      // Underscore-prefixed names are intentionally unused.
      '@typescript-eslint/no-unused-vars': [
        'error',
        { argsIgnorePattern: '^_', varsIgnorePattern: '^_', caughtErrorsIgnorePattern: '^_' },
      ],
    },
  },
  {
    // Specs drive Angular test APIs that are typed `any` at the boundary
    // (fixture.nativeElement, JSON files). Source code carries the type-aware rules;
    // asserting them here would mean a cast at every call into the framework.
    files: ['**/*.spec.ts'],
    rules: {
      '@typescript-eslint/no-unsafe-assignment': 'off',
      '@typescript-eslint/no-unsafe-member-access': 'off',
      '@typescript-eslint/no-unsafe-call': 'off',
      '@typescript-eslint/no-unsafe-argument': 'off',
      '@typescript-eslint/await-thenable': 'off',
    },
  },
  ...PACKAGES.map((pkg) => ({
    files: [`packages/${pkg}/**/*.ts`],
    rules: restrictedImports(pkg),
  })),
  {
    // What a package gives the specs (`@respawn/x/testing`) is theirs: the app never ships it.
    files: ['packages/**/*.ts'],
    ignores: ['**/*.spec.ts', '**/testing/**'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            {
              group: ['@respawn/*/testing'],
              message: 'Fixtures are for the specs: the app is built without them.',
            },
          ],
        },
      ],
    },
  },
  // Repeats each package's patterns rather than adding to them: in flat config a later block
  // setting the same rule replaces it outright for the files it matches.
  ...HAS_PAGES.map((pkg) => ({
    files: [`packages/${pkg}/**/components/**/*.ts`],
    rules: restrictedImports(pkg, [NO_PAGE_FROM_COMPONENT]),
  })),
  {
    files: ['**/*.html'],
    extends: [...angular.configs.templateRecommended, ...angular.configs.templateAccessibility],
    rules: {
      // `x != null` is the intentional "neither null nor undefined" check in templates.
      '@angular-eslint/template/eqeqeq': ['error', { allowNullOrUndefined: true }],
      // No text written in a template: every sentence comes from the translation files.
      // Text nodes: Angular's own i18n rule with its id and attribute checks turned off,
      // which leaves the part that matters with Transloco, a text node that is not an
      // expression. Its attribute check would flag every attribute, technical ones included.
      '@angular-eslint/template/i18n': [
        'error',
        { checkId: false, checkText: true, checkAttributes: false },
      ],
      // Attributes: the ones a person reads or hears are named here, and refused when they
      // hold a literal, written plainly (`title="Sync"`) or as a bound string
      // (`[title]="'Sync'"`). An empty one stays allowed: `alt=""` marks a decoration.
      'no-restricted-syntax': [
        'error',
        {
          // Not `disabled`: it drops the focus to the page, and a button that waits keeps it.
          selector: "Element[name='button'] > BoundAttribute[name='disabled']",
          message:
            'A button that waits is [attr.aria-disabled] with a guard in its handler, never disabled.',
        },
        {
          selector: `TextAttribute[name=${SPOKEN_ATTRIBUTES}][value=/\\S/]`,
          message: NO_TEXT_IN_ATTRIBUTE,
        },
        {
          selector: `BoundAttribute[name=${SPOKEN_ATTRIBUTES}] > ASTWithSource > LiteralPrimitive[value=/\\S/]`,
          message: NO_TEXT_IN_ATTRIBUTE,
        },
        {
          // The dev server sends no content security policy: without this, such an attribute
          // breaks in the image only. `[style.x]` and `[style]` go through the CSSOM, which it allows.
          // A handler attribute is looked for on native elements only: a component's input may be
          // named `only` or `once`. HTML names have no case, the parser keeps it.
          selector:
            'TextAttribute[name=/^style$/i], BoundAttribute[name=/^style$/i][__originalType=1], Element[name=/^[^-]+$/] > TextAttribute[name=/^on[a-z]+$/i]',
          message:
            'The content security policy refuses an inline style or script: bind [style.x], listen with (event).',
        },
      ],
    },
  },
  {
    // Not screens: the document the app is mounted in, whose text is read before any
    // translation can load, the pages shipped as they are, which are not Angular's, and the
    // small host templates the specs write for themselves.
    files: ['packages/app/src/index.html', 'packages/app/public/**/*.html', '**/*.spec.ts/*.html'],
    rules: {
      '@angular-eslint/template/i18n': 'off',
      'no-restricted-syntax': 'off',
    },
  },
);
