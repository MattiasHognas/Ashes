// expect: used! 10b!16b? 1000
// The declining helper is used: called once, its result printed before the rest.
// A closure a call built over a part of a let-owned list is returned through a wrapper and kept beside
// another beside a used declining helper: the part is passed as an arena copy, the list is released,
// and the closures are read after further allocations
let adder (x: Str) =
    given (y) -> x + y

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let labelAdder (n: Int) =
    (let parts = ["a" + Ashes.Text.fromInt(n), Ashes.Text.fromInt(n * 2) + "b"]
    in
        match parts with
            | first :: rest ->
                match rest with
                    | second :: _ -> adder(second)
                    | [] -> adder(first)
            | [] -> adder(""))

let wrapped (n: Int) = labelAdder(n + 1)

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let kept = wrapped(4)

let other = wrapped(7)

let spent = noise(1000)([])

Ashes.IO.print(kept("!") + other("?") + " " + Ashes.Text.fromInt(spent))
