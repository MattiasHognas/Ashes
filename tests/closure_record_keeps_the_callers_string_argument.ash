// A function stores its string parameter in a record with a closure field. Such a record stays in
// the arena and releases nothing, so the function keeps the caller's argument as it is instead of
// copying it onto the reference-counted heap at entry, and the program ends with nothing live.
// expect: A1 pA1 3
type Region =
    | moduleName: Str
    | packageId: Str
    | step: Int -> Int

let region (name: Str) =
    Region(moduleName = name, packageId = "p" + name, step = given (x: Int) -> x + 1)

let r = region("A" + "1")

Ashes.IO.print(r.moduleName + " " + r.packageId + " " + Ashes.Text.fromInt(r.step(2)))
