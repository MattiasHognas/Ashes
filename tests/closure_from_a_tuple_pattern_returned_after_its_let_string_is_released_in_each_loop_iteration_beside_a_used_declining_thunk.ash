// expect: 10000789895
// A closure read out of an arena tuple by a pattern and returned, its let-bound captured string
// released at the end of the let, made and called in each of 100000 loop iterations. Beside a
// used declining thunk.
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
        let pairUp (x: Int) = (x + x, tag)
        in
            let p = (pairUp, 1)
            in
                match p with
                    | (f, _) -> f)

let recursive go (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let g = run(["ab" + Ashes.Text.fromInt(i), "cd"])
        in
            match g(i) with
                | (v, t) -> go(i - 1)(acc + v + Ashes.Text.byteLength(t))

let r = go(100000)(0)

let s =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)([])

r + s
|> Ashes.Text.fromInt
|> Ashes.IO.print
