import {
  type SchemaPath,
  maxLength,
  required,
  requiredError,
  validate,
} from '@angular/forms/signals';

/**
 * The rules of a display name, the API's own: there is something to show once the spaces
 * around it are taken away, and at most 100 characters, its limit.
 */
export function displayNameRules(path: SchemaPath<string>): void {
  required(path);
  validate(path, ({ value }) => (value().trim() ? null : requiredError()));
  maxLength(path, 100);
}
