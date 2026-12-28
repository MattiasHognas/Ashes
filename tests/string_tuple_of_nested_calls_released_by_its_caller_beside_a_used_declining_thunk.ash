// expect: used! none 1k1b1b 1k1b1b 1k1b1b 1k1b1b 1z 241keep42keep42keep42keep42keep
// Functions that pass their string through two calls and return it in a nested tuple: the reference
// their entry took to the string was released by nothing. The caller takes the tuple over and
// releases it, over 0, 1, 2, 3 and 100,000 rounds, with one kept across further allocations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) (acc: Str) =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) + "z")

let wrap (k: Int) (x: Str) =
    if k % 3 == 1
    then (k, x)
    else
        match Some(k) with
            | Some(j) -> (j, "fixed")
            | None -> (0, x)

let run x =
    match Some(1) with
        | Some(k) -> (k, x)
        | None -> (0, x)

let pair x = (x, x)

let twice x =
    x
    |> run
    |> run

let both x =
    x
    |> pair
    |> pair

let swap x =
    if Ashes.Text.byteLength(x) > 3
    then (1, x)
    else (2, x + x)

let recursive loop (n: Int) (last: Str) =
    if n == 0
    then last
    else
        match twice(Ashes.Text.fromInt(n) + "k") with
            | (_, (_, c)) ->
                match both(Ashes.Text.fromInt(n) + "b") with
                    | ((p, _), (_, q)) ->
                        match swap(p + q) with
                            | (_, s) ->
                                match wrap(n)(c + s) with
                                    | (_, w) -> loop(n - 1)(w)

let kept = twice(Ashes.Text.fromInt(41) + "keep")

let keptBoth = both(Ashes.Text.fromInt(42) + "keep")

let noise = churn(1000)("")

let shown =
    match kept with
        | (a, (b, c)) ->
            match keptBoth with
                | ((p, q), (r, s)) -> Ashes.Text.fromInt(a + b) + c + p + q + r + s

Ashes.IO.print(usedThunk(0) + " " + loop(0)("none") + " " + loop(1)("") + " " + loop(2)("") + " " + loop(3)("") + " " + loop(100000)("") + " " + noise + " " + shown)
