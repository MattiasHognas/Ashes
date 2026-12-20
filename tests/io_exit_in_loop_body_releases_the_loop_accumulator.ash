// exit: 188
// expect: x699! 700
// A tail-recursive loop that ends the program from its body releases the accumulator it owns, as
// its return would: the list built over 700 iterations is released before the process exits.
let recursive len xs acc =
    match xs with
        | [] -> acc
        | _ :: rest -> len(rest)(acc + 1)

let recursive collect (i: Int) (seen: List(Str)) =
    if i == 700
    then
        match seen with
            | [] -> 0
            | last :: _ ->
                let _ =
                    Ashes.IO.print(last + " " + Ashes.Text.fromInt(len(seen)(0)))
                in Ashes.IO.exit(len(seen)(0) % 256)
    else collect(i + 1)("x" + Ashes.Text.fromInt(i) + "!" :: seen)

collect(0)([])
