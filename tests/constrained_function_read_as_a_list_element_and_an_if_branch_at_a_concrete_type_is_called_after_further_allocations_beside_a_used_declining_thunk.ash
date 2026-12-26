// expect: 2000ab72lit6ab7
// A constrained local function read as a plain value at a concrete type (a list literal's element
// beside a closure of that type, an if branch) is applied to its evidence there. Beside a used
// declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let run (b: Bool) (tag: Str) =
    (let pairUp x = (x + x, tag)
    in
        let fs =
            [pairUp, given (y: Int) -> (y, "lit")]
        in
            let picked =
                if b
                then pairUp
                else
                    given (y: Int) -> (y + 1, "other")
            in
                let s =
                    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)([])
                in
                    match fs with
                        | g :: h :: _ ->
                            match (g(s), h(2), picked(3)) with
                                | ((v, t), (w, u), (z, r)) -> Ashes.Text.fromInt(v) + t + Ashes.Text.fromInt(w) + u + Ashes.Text.fromInt(z) + r
                        | _ -> "none")

"ab" + Ashes.Text.fromInt(7)
|> run(true)
|> Ashes.IO.print
