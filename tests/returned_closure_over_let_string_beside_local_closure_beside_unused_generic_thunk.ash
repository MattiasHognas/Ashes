// The returned arena closure reads s after mk returns: s is kept, 1 cell stays live at exit (sound, a leak).
// expect: item34z0
let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let thunk f x =
    given (_u) -> f(x)

let mkStr (n: Int) = "item" + Ashes.Text.fromInt(n)

let mk (n: Int) =
    (let s = mkStr(n)
    in
        let deco =
            given (t: Str) -> t + Ashes.Text.fromInt(n + 1)
        in
            given (name: Str) -> deco(s) + name)

let g = mk(3)

let spent = noise(1000)(0)

Ashes.IO.print(g("z") + Ashes.Text.fromInt(spent - spent))
