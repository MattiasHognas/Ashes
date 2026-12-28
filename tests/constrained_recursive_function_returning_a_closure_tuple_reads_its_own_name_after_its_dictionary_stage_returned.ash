// expect: 164 164 164 170 1168 1168 1174
// `levels` adds values of an open type inside the closures it returns, so it takes a dictionary
// first and returns a counted closure for the rest. That closure captures the function's own name
// for the recursive call: a closure rebuilt in the arena of the dictionary stage, which resets its
// arena when it returns. The next allocation of the caller overwrote it, and the recursive call read
// its environment from the overwritten cell. Each level wraps the closure of the level below, at
// depths of zero, one, two and two thousand, and the results are read after further allocations.
let recursive grow (n: Int) (s: Str) =
    if n == 0
    then s
    else grow(n - 1)(s + s)

let base = grow(3)("0123456789")

let same q = q

let recursive levels (n: Int) =
    if n == 0
    then
        let text = base + "z"
        in
            let pairUp x = (x + x, text)
            in
                let p = (pairUp, text)
                in same(p)
    else
        match levels(n - 1) with
            | (g, u) ->
                let text = base + Ashes.Text.fromInt(n)
                in
                    let pairUp x =
                        match g(x) with
                            | (b, _) -> (b, text)
                    in
                        let p = (pairUp, text)
                        in same(p)

let useLevels (n: Int) =
    match levels(n) with
        | (f, u) ->
            match f(1) with
                | (a, t) -> a + Ashes.Text.byteLength(t + u)

let recursive churn (i: Int) acc =
    if i <= 0
    then acc
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let run (n: Int) =
    match levels(n) with
        | (f, u) ->
            let spare =
                []
                |> churn(1000)
                |> Ashes.Collection.List.length
            in
                match f(3) with
                    | (a, t) -> a + Ashes.Text.byteLength(t + u) + spare

Ashes.IO.print(Ashes.Text.fromInt(useLevels(0)) + " " + Ashes.Text.fromInt(useLevels(1)) + " " + Ashes.Text.fromInt(useLevels(2)) + " " + Ashes.Text.fromInt(useLevels(2000)) + " " + Ashes.Text.fromInt(run(0)) + " " + Ashes.Text.fromInt(run(1)) + " " + Ashes.Text.fromInt(run(2000)))
