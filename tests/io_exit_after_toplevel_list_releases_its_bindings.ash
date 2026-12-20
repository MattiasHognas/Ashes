// exit: 3
// expect: 2000 x1
// A program ending through `Ashes.IO.exit` releases its top-level bindings first, as its normal
// end does: the list and its strings are released before the process exits with the chosen code.
let recursive build n acc =
    if n == 0
    then acc
    else build(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let recursive len xs acc =
    match xs with
        | [] -> acc
        | _ :: rest -> len(rest)(acc + 1)

let xs = build(2000)([])

let first =
    match xs with
        | [] -> "none"
        | head :: _ -> head

let _ =
    Ashes.IO.print(Ashes.Text.fromInt(len(xs)(0)) + " " + first)

Ashes.IO.exit(3)
