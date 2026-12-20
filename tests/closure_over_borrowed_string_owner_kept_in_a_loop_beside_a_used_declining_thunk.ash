// expect: used! <1-1 <2-4 <3-9 <4-16 <5-25 1000
// The declining helper is used: called once, its result printed before the rest.
// Closures a call built over a let-owned string in each iteration of a loop, beside a used
// declining helper: the string is passed as an arena copy and released, and the closures are read
// after further allocations
let adder (x: Str) =
    given (y) -> y + x

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive collect (n: Int) (acc: List(Str -> Str)) =
    if n == 0
    then acc
    else
        let label = Ashes.Text.fromInt(n) + "-" + Ashes.Text.fromInt(n * n)
        in collect(n - 1)(adder(label) :: acc)

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let recursive applyAll (fs: List(Str -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: more -> applyAll(more)(acc + f("<") + " ")

let kept = collect(5)([])

let spent = noise(1000)([])

Ashes.IO.print(applyAll(kept)("") + Ashes.Text.fromInt(spent))
