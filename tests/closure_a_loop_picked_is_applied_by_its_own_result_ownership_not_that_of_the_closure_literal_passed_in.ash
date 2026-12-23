// expect: none,none,none,n2,n99998;none|none|n2|n99998;k2k2none!none!;6;1000
// A loop that keeps the closure it was given or replaces it with one over a string it built
// (`fold(step)(limit)(last)`), called with a closure literal: the given closure returns a string
// it owns, the loop's own returns its captured string, which it still holds. The call's result
// closure was named for the literal in the argument, so the string of the loop's closure was
// released by the caller and again with the closure. The closures are applied at once, bound to
// top-level names and applied twice, and kept and read after 1,000 further allocations, for
// loops of 0, 1, 2, 3 and 100,000 steps.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let recursive fold (step: Int) (limit: Int) (last: Int -> Str) =
    if step >= limit
    then last
    else
        match step % 3 with
            | 2 ->
                let s = "n" + Ashes.Text.fromInt(step)
                in
                    fold(step + 1)(limit)(given (_) -> s)
            | _ -> fold(step + 1)(limit)(last)

let recursive keyed (step: Int) (limit: Int) (last: Int -> Str) =
    if step >= limit
    then last
    else
        let s = "k" + Ashes.Text.fromInt(step)
        in
            keyed(step + 1)(limit)(given (_) -> s)

let none =
    fold(0)(0)(given (_) -> "none")

let two =
    fold(0)(3)(given (_) -> "none")

let many =
    fold(0)(100000)(given (_) -> "none")

let key =
    keyed(0)(3)(given (_) -> "none")

let bang =
    keyed(3)(3)(given (x) ->
        "none" + (if x == 0
        then "!"
        else "?"))

let count = churn(1000)([])

let lengths =
    Ashes.Text.byteLength(none(0)) + Ashes.Text.byteLength(two(0))

Ashes.IO.print(fold(0)(0)(given (_) -> "none")(0) + "," + fold(0)(1)(given (_) -> "none")(0) + "," + fold(0)(2)(given (_) -> "none")(0) + "," + fold(0)(3)(given (_) -> "none")(0) + "," + fold(0)(100000)(given (_) -> "none")(0) + ";" + none(0) + "|" + none(1) + "|" + two(0) + "|" + many(1) + ";" + key(0) + key(1) + bang(0) + bang(0) + ";" + Ashes.Text.fromInt(lengths) + ";" + Ashes.Text.fromInt(count))
