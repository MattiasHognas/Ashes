// expect: used! 0 2068 2148 24155358
// A function returning the arena tuple a call handed back (`let p = (pairUp, 1) in same(p)`, pairUp
// constrained over Add) kept the counted closure the read of p took over in an owned slot: the
// result reached it and nothing released it, with its environment, the captured string and its copy
// of the dictionary. The function returns a tuple around the closure's arena copy and releases the
// slot, and that of the other arm of `either(c)(same(p))(r)`. The string of `pickText(p)` is read
// out of the closure's own environment. Kept and fresh results, in 0, 1, 2 and 2,000 rounds. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let same q = q

let pickText q =
    match q with
        | (f, n) ->
            match f(n) with
                | (_, t) -> (f, t)

let either (c: Bool) a b =
    if c
    then a
    else b

let run (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "!"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let p = (pairUp, 1)
            in same(p))

let runTwo (c: Bool) (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "?"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let pairDown x = (x + x + x, tag + "d")
            in
                let p = (pairUp, 1)
                in
                    let r = (pairDown, 2)
                    in
                        either(c)(same(p))(r))

let runText (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let pairUp (x: Int) = (x + x, tag)
        in
            let p = (pairUp, 1)
            in pickText(p))

let plain (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "%"
            | [] -> "none"
    in
        let pairUp (x: Int) = (x + x, tag)
        in
            let g = same(pairUp)
            in same((g, "lit" + tag)))

let use (n: Int) q =
    match q with
        | (f, k) ->
            match f(n + k) with
                | (v, t) -> v + Ashes.Text.byteLength(t)

let useText (n: Int) q =
    match q with
        | (f, k) ->
            match f(n) with
                | (v, t) -> v + Ashes.Text.byteLength(t + k)

let kept = run(["ab" + Ashes.Text.fromInt(7), "cd"])

let keptText = runText(["tx" + Ashes.Text.fromInt(7), "cd"])

let keptPlain = plain(["pl" + Ashes.Text.fromInt(7), "cd"])

let once (n: Int) =
    (let s =
        noise(if n == 1
        then 1000
        else 3)([])
    in
        use(n)(kept) + use(s)(run(["r" + Ashes.Text.fromInt(n)])) + useText(n)(keptText) + useText(n)(runText(["r" + Ashes.Text.fromInt(n)])) + useText(n)(keptPlain) + useText(n)(plain(["r" + Ashes.Text.fromInt(n)])) + use(n)(runTwo(n > 1)(["t" + Ashes.Text.fromInt(n)])))

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else loop(n - 1)(acc + once(n))

Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(2000)(0)))
