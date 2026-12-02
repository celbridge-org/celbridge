# Packages

Packages extend Celbridge with editor contributions: packages contribute, projects instantiate. Packages run inside a WebView2 control and communicate with the host via JSON-RPC. Web content (HTML, JavaScript, CSS) is typical but not required.

## Package folders

A package is a direct subfolder of a package folder, with a `package.toml` at its root, e.g. `packages/my-widget/package.toml`. Every project has the package folder `packages/`. The project file can list more in `folders` in its `[celbridge.packages]` table (see `project_structure`). Name each package's folder in kebab-case.

Discovery runs when the project loads. It lists each package folder and reads the manifest in each subfolder. A `package.toml` anywhere else is an ordinary file. That includes a manifest at the project root, one in a folder that is not a package folder, and one nested inside a package. A listed folder is refused when it is the project root, a folder inside `.git`, a package, or a folder inside a package. The load report names each refused folder. A missing listed folder adds no packages. A change to the list applies when the project reloads.

## Creating a package

There is no scaffolding tool — a package is a folder with a manifest. Write `packages/my-widget/package.toml` with the file tools using the manifest shape below, and the package is discovered on the next project load. A discovered package is active by default: its editors open matching files with no `.celbridge` entry required. A project touches the `.celbridge` file only to deviate from the defaults. A project disables a package by listing the package in `disabled` in the `[celbridge.packages]` table, and configures a contribution with a `[[contribution]]` entry (see `project_structure`).

## Manifest (`package.toml`)

Every package needs a `package.toml` at the root of its folder, with at least a `[package]` section containing `name`:

```toml
[package]
name = "my-widget"        # identifier
title = "My Widget"       # display name
package-version = "1.2.0" # the package's own version

[contributes]
editors = ["my-editor.editor.toml"]
```

**Required:** `name`. **Optional:** `title` and `package-version`. The `title` is the package's display name (the product), shown in Project Settings. Name it distinctly from its editors' `display-name` values, which name each editor for what it *is* (e.g. a `Scratchpad` package shipping a `Scratchpad Editor`), so a single-editor package does not read the same name twice. The `[contributes].editors` array lists the editor manifests (`*.editor.toml`) provided by the package. Every editor declares a `type`: `"document"` editors edit matching files (read `document_editor_contributions` for the manifest, handler, and read-only contract); `"utility"` editors are workspace fixtures that own state files under the hidden `utils:` root (read `utility_documents`).

A package name uses lowercase ASCII letters and digits, starts with a letter, and separates words with single hyphens. It has 1 to 64 characters. The manifest carries no author field.

The `package-version` is three dot-separated numbers, for example `1.2.0`, written without a `v` prefix or a suffix. A manifest without one is version `1.0.0`. A malformed version stops the package loading, and `app_list_packages` lists it among the load failures.

## Secrets

A package can need a secret from the user, for example an API key for a cloud service. The package declares the secret in a `[[secrets]]` list in `package.toml`:

```toml
[package]
name = "agent-editor"
title = "Agent_Package_Name"
developer-tools = "block"

[[secrets]]
key = "agent_api_key"
display-name = "Agent_Secret_ApiKey_Name"
description = "Agent_Secret_ApiKey_Description"
```

Each entry needs all three keys. The `key` names the secret. The key uses lowercase ASCII letters and digits, starts with a letter, and separates words with single underscores. A page reads the secret as a property, for example `client.secrets.agent_api_key`. The `display-name` and the `description` are localization keys, or plain text. The description tells the user what to enter and where to get it. A key of the wrong form stops the package loading. So does a repeated key, or an entry that leaves out one of the three keys.

The user enters each value in the Secrets section of Project Settings. Each project keeps its own values, encrypted on the user's computer. Only the package's own pages get the values, and no tool reads them. When a package needs a secret, point the user to the Secrets section. Never ask the user to paste a secret into a file or into the chat.

## Developer Tools policy

The `developer-tools` key in the `[package]` table sets whether Developer Tools reach the package's pages:

- `"allow"` follows the user's Developer Tools setting. A package without the key allows Developer Tools.
- `"block"` keeps the browser developer tools and every `webview_*` tool away from the package's pages, whatever the setting says.

Any other value stops the package loading. With Developer Tools on, an agent can read a secret from a page's network activity, or run script that reads `client.secrets`. So a package with secrets usually blocks Developer Tools.

## Installed packages

`app_list_packages` reports each project package's name, package version, and folder, plus any load failures such as a duplicate-name fault, and `app_get_state` carries the same packages as a summary. Both report the packages as the project loaded. A package added, removed or edited on disk during the session shows after the project reloads, so read the `package.toml` and `.celbridge` files to see what a project declares now.

`explorer_archive` and `explorer_extract` zip and unzip against the project tree, useful for staging or vendoring a package by hand.

For the JS proxy conventions packages need at runtime, see `agent_instructions`.
