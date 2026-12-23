// expect: used! k1t1l1k1k1t1t1l1k1k1t1t1l1k1k1t1t1l1k1k1t1t1l1 k1t1l11000k1k1t1t1l11000k1k1t1t1l11000k1k1t1t1l11000 1028 k1t1l1k1k1t1t1l1k1k1t1t1l1k1k1t1t1l1k1k1t1t1l1 k1t1l11000k1k1t1t1l11000k1k1t1t1l11000k1k1t1t1l11000 1028
// A loop swaps two closure parameters, or turns three with a new closure coming in, beside a
// wrapper closure over them that stays in the arena, and returns the wrapper; another returns the
// parameter itself. The returned closure still calls closures the loop keeps a reference to for
// its parameters, and those it replaced beside a wrapper that might call them: the caller that
// asks for the owners behind the closure is handed them with it. The result is called at once,
// bound and called after 1,000 further allocations, and kept in a list. Lists of 5 and 500
// elements; 0, 1, 2, 1,000 and 50,000 rounds.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let headLen xs =
    match xs with
        | x :: _ -> Ashes.Text.byteLength(x)
        | [] -> 0

let push x xs = x :: xs

let mk (xs: List(Str)) =
    (let ys = push("q")(xs)
    in
        given (k: Str) ->
            k + Ashes.Text.fromInt(headLen(ys)))

let recursive runAll (acc: Int) (fs: List(Str -> Str)) =
    match fs with
        | [] -> acc
        | f :: rest ->
            runAll(acc + Ashes.Text.byteLength(f("/")))(rest)

let recursive noise (i: Int) acc =
    if i <= 0
    then Ashes.Collection.List.length(acc)
    else noise(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive swapOut (i: Int) (a: Str -> Str) (b: Str -> Str) (w: Str -> Str) =
    if i <= 0
    then w
    else
        swapOut(i - 1)(b)(a)(given (u) -> a(u) + b(u))

let recursive turnOut (i: Int) (a: Str -> Str) (b: Str -> Str) (c: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then w
    else
        let next = mk(xs)
        in
            turnOut(i - 1)(b)(c)(next)(given (u) -> a(u) + c(u))(xs)

let recursive lastOut (i: Int) (a: Str -> Str) (b: Str -> Str) xs =
    if i <= 0
    then a
    else
        let next = mk(xs)
        in lastOut(i - 1)(b)(next)(xs)

let atOnce (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        swapOut(n)(mk(big))(mk("z" :: big))(mk(big))("k") + turnOut(n)(mk(big))(mk("z" :: big))(mk("zz" :: big))(mk(big))(big)("t") + lastOut(n)(mk(big))(mk("z" :: big))(big)("l"))

let later (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        let f =
            big
            |> mk
            |> swapOut(n)(mk(big))(mk("z" :: big))
        in
            let g =
                turnOut(n)(mk(big))(mk("z" :: big))(mk("zz" :: big))(mk(big))(big)
            in
                let h =
                    lastOut(n)(mk(big))(mk("z" :: big))(big)
                in
                    let z = noise(1000)([])
                    in f("k") + g("t") + h("l") + Ashes.Text.fromInt(z))

let made (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        big
        |> mk
        |> swapOut(n)(mk(big))(mk("z" :: big)))

let madeTurn (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        turnOut(n)(mk(big))(mk("z" :: big))(mk("zz" :: big))(mk(big))(big))

let kept (size: Int) =
    (let fs = [made(size)(0), made(size)(1), made(size)(2), made(size)(1000), madeTurn(size)(0), madeTurn(size)(1), madeTurn(size)(2), madeTurn(size)(1000)]
    in
        let z = noise(1000)([])
        in Ashes.Text.fromInt(runAll(0)(fs) + z))

let rows (size: Int) = atOnce(size)(0) + atOnce(size)(1) + atOnce(size)(2) + atOnce(size)(1000) + atOnce(size)(50000) + " " + later(size)(0) + later(size)(1) + later(size)(2) + later(size)(1000) + " " + kept(size)

Ashes.IO.print(usedThunk(0) + " " + rows(5) + " " + rows(500))
