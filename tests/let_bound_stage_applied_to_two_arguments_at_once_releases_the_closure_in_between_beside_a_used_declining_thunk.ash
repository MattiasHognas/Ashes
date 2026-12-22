// expect: used!11i3#4p,6i3#3p;10i2#3p,5i2#3p;9i1#2p,4i1#3p;|6k9#3p,10k9#5p|1000
// A let names the stage a function call returns and applies it to two arguments at once
// (`g(2)(7)`); the closure the first application builds is released once the string is settled,
// in a loop and in a tuple read after 1,000 further allocations.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let pair (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let mk (k: Int) (y: Int) =
            let own = Ashes.Text.fromInt(k + y) + "p"
            in
                given (x) -> Ashes.Text.fromInt(x + k + y) + tag + own
        in mk(1))

let recursive loop (n: Int) (acc: Str) =
    if n == 0
    then acc
    else
        let g = pair(["i" + Ashes.Text.fromInt(n)])
        in
            let r = g(n)(7) + "," + g(2)(n)
            in loop(n - 1)(acc + r + ";")

let keep (n: Int) =
    (let g = pair(["k" + Ashes.Text.fromInt(n)])
    in (g(2)(3), g(4)(5)))

let kept = keep(9)

let spent = churn(1000)([])

let shown =
    match kept with
        | (a, b) -> a + "," + b

Ashes.IO.print(usedThunk(0) + loop(3)("") + "|" + shown + "|" + Ashes.Text.fromInt(spent))
