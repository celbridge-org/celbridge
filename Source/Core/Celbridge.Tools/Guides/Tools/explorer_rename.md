# explorer_rename

Shows the rename dialog for a file or folder. The dialog opens preseeded with the current name and the user types the new name. Use `explorer_move` to rename silently to a known new name without surfacing UI.

A paired `.cel` sidecar is renamed alongside its parent. References to the renamed resource in other files still name the old key. The project file, `project.celbridge` in the project folder, can't be renamed.

This tool returns no detail about a rename that fails. Use `explorer_move` to get a structured response that lists each failure.

## Returns

`"ok"` on success. If the user cancels the dialog, the result is still success and nothing is renamed.
