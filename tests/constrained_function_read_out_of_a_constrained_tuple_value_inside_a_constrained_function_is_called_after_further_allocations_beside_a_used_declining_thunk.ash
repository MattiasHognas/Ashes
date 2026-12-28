// expect: 2000ab7
// A constrained local function captured by a constrained tuple value inside a constrained
// function is applied to the tuple's own dictionary when the tuple is built; the function picked
// out of it is returned, applied at top level and its result read after 1,000 further
// allocations. Beside a used declining thunk.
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
                match p with
                    | (f, _) -> f)

let g = run(["ab" + Ashes.Text.fromInt(7), "cd"])

let s =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)([])

match g(s) with
    | (v, t) -> Ashes.IO.print(Ashes.Text.fromInt(v) + t)
