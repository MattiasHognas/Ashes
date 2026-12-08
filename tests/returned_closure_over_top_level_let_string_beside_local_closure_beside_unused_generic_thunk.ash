// expect: item34z0
let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let mkStr (n: Int) = "item" + Ashes.Text.fromInt(n)

let k = 3

let thunk f x =
    given (_u) -> f(x)

let g =
    (let s = mkStr(k)
    in
        let deco =
            given (t: Str) -> t + Ashes.Text.fromInt(k + 1)
        in
            given (name: Str) -> deco(s) + name)

let spent = noise(1000)(0)

Ashes.IO.print(g("z") + Ashes.Text.fromInt(spent - spent))
