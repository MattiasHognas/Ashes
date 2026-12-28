// expect: used! 12t7t7 10t7 10t7 10t7 10t7 10t7 12t7 5000 1000
// A constrained local function read at a closed type, through an identity function or an annotated
// let, and stored in a list, a pair, an option or a list beside a constant: its applied closure
// captures the function's dictionary at the function's open type, judged by every closure the
// program makes that could be an instance of it, so the closure type is counted closure data and
// the literal holding the applied closure owns it. Read after 1,000 further allocations, and made in
// a loop of 1,000 iterations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let apply (f: Int -> (Int, Str)) (x: Int) = f(x)

let keep (g: Int -> (Int, Str)) = g

let show (r: (Int, Str)) =
    match r with
        | (v, t) -> Ashes.Text.fromInt(v) + t

let makeKept (n: Int) =
    (let tag = "t" + Ashes.Text.fromInt(n)
    in
        let pairUp x = (x + x, tag)
        in
            let h = keep(pairUp)
            in [h, h])

let makeList (n: Int) =
    (let tag = "t" + Ashes.Text.fromInt(n)
    in
        let pairUp x = (x + x, tag)
        in
            let h : Int -> (Int, Str) = pairUp
            in [h])

let makePair (n: Int) =
    (let tag = "t" + Ashes.Text.fromInt(n)
    in
        let pairUp x = (x + x, tag)
        in
            let h : Int -> (Int, Str) = pairUp
            in (h, 1))

let makeSome (n: Int) =
    (let tag = "t" + Ashes.Text.fromInt(n)
    in
        let pairUp x = (x + x, tag)
        in
            let h : Int -> (Int, Str) = pairUp
            in Some(h))

let makeAlias (n: Int) =
    (let tag = "t" + Ashes.Text.fromInt(n)
    in
        let pairUp x = (x + x, tag)
        in
            let h : Int -> (Int, Str) = pairUp
            in
                let g = h
                in [keep(g)])

let firstOf (fs: List(Int -> (Int, Str))) (x: Int) =
    match fs with
        | f :: _ ->
            x
            |> f
            |> show
        | [] -> "none"

let pairOf (p: (Int -> (Int, Str), Int)) (x: Int) =
    match p with
        | (f, _) ->
            x
            |> f
            |> show

let someOf (o: Maybe(Int -> (Int, Str))) (x: Int) =
    match o with
        | Some(f) ->
            x
            |> f
            |> show
        | None -> "none"

let recursive loop i acc =
    if i == 0
    then acc
    else
        match makePair(i) with
            | (f, k) ->
                match f(2) with
                    | (v, _) -> loop(i - 1)(acc + v + k)

let kept = makeKept(7)

let listed = makeList(7)

let paired = makePair(7)

let some = makeSome(7)

let aliased = makeAlias(7)

let noise = churn(1000)([])

let twice =
    match kept with
        | f :: g :: _ ->
            match apply(f)(5) with
                | (v, t) ->
                    match g(1) with
                        | (w, u) -> Ashes.Text.fromInt(v + w) + t + u
        | _ -> "short"

usedThunk(Unit) + " " + twice + " " + firstOf(listed)(5) + " " + pairOf(paired)(5) + " " + someOf(some)(5) + " " + firstOf(aliased)(5) + " " + firstOf(kept)(5) + " " + firstOf(kept)(6) + " " + Ashes.Text.fromInt(loop(1000)(0)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) |> Ashes.IO.print
