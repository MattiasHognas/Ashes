// expect: 42ab7 2002ab7
// A constrained local function in a tuple value read twice, each read applying its evidence anew,
// the second after further allocations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let run (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let p = (pairUp, 1)
            in
                let a =
                    match p with
                        | (f, n) ->
                            match f(n + 20) with
                                | (v, t) -> Ashes.Text.fromInt(v) + t
                in
                    let s =
                        noise(Ashes.Text.byteLength(usedThunk(0)) + 995)([])
                    in
                        let b =
                            match p with
                                | (f, n) ->
                                    match f(n + s) with
                                        | (v, t) -> Ashes.Text.fromInt(v) + t
                        in a + " " + b)

["ab" + Ashes.Text.fromInt(7), "cd"]
|> run
|> Ashes.IO.print
