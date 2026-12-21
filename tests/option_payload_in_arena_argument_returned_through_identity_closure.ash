// expect: __y_7/2 __y_8/2 3893
// A name matched out of `Some(binding)` goes into an arena cell (`Var(binding)`) that an identity
// closure hands back inside the function's tuple result: the result is copied onto the counted
// heap and the cell's retained reference released; the names are read after 1,000 allocations.
type Ex =
    | Var(Str)
    | Lit(Int)

let recursive active (method: Str) (entries: List((Str, Str))) =
    match entries with
        | [] -> None
        | (entryMethod, binding) :: rest ->
            if entryMethod == method
            then Some(binding)
            else active(method)(rest)

let build (method: Str) lower (entries: List((Str, Str))) =
    match active(method)(entries) with
        | Some(binding) -> (lower(Var(binding)), Ashes.Collection.List.length(entries))
        | None -> (Lit(0), 0)

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let probe (k: Int) =
    build("b")(given (e) -> e)([("a", "__x_" + Ashes.Text.fromInt(k)), ("b", "__y_" + Ashes.Text.fromInt(k))])

let first = probe(7)

let second = probe(8)

let total = noise(1000)(0)

let show (pair: (Ex, Int)) =
    match pair with
        | (Var(s), n) -> s + "/" + Ashes.Text.fromInt(n)
        | (Lit(i), n) -> Ashes.Text.fromInt(i + n)

Ashes.IO.print(show(first) + " " + show(second) + " " + Ashes.Text.fromInt(total))
