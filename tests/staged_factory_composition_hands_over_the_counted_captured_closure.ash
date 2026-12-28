// A curried factory composes with itself through staged calls (wrap(wrap(g)("w"))("+")), and a
// thunk-style factory stores its results in a list: each factory's returned closure captures a
// function value handed in as a parameter. That captured closure lives on the counted heap, so the
// environment copy takes a reference of its own — a raw shared word would leave the cell to its
// original owner's release while the composed copy still points at it.
// expect: 1b7$w+
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let single (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "$"
            | [] -> "none"
    in
        given (x: Int) -> Ashes.Text.fromInt(x) + tag)

let wrap (f: Int -> Str) (suffix: Str) =
    given (x: Int) -> f(x) + suffix

let wrappedTwice (n: Int) =
    (let g = single(["b" + Ashes.Text.fromInt(n)])
    in
        wrap(wrap(g)("w"))("+"))

1
|> wrappedTwice(7)
|> Ashes.IO.print
