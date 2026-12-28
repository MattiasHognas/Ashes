// expect: s11,s1C2,s1+s1as1s1s1,s1,s12,s11,s181 s37,s3C2,s3s3s3s3ms3,s3,s3h1,s23,s12,s11,s2g2,s33,s381 s44,s4c1,s4+s4as4rs4s4l,s4L,s42,s3h1,s23,s12,s11,s2g2,s33,s4g4,s481 5528used!
// A let names a closure one arm hands to a call and another puts into a pair, a list, Some(..), a
// record or a closure literal as it is. The arms are taken in turn, once and in a list a recursive
// function builds or a loop gathers; every closure is called after other strings were built.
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

type Rec =
    | run: Unit -> Str
    | mark: Int

let mk (t: Str) =
    given (u: Unit) -> t

let wrap (f: Unit -> Str) (s: Str) =
    given (u: Unit) -> f(u) + s

let same (f: Unit -> Str) = f

let pack (f: Unit -> Str) = (f, 7)

let packText (t: Str) = (t, 8)

let pick (f: Unit -> Str) (g: Unit -> Str) (n: Int) =
    if n % 2 == 0
    then f
    else g

let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let recursive noise (n: Int) (acc: Str) =
    if n <= 0
    then Ashes.Text.length(acc)
    else noise(n - 1)(acc + str(n))

let arms (n: Int) =
    (let k =
        n
        |> str
        |> mk
    in
        match n % 6 with
            | 0 -> (wrap(k)("w"), 0)
            | 1 -> (k, 1)
            | 2 -> (same(k), 2)
            | 3 -> pack(k)
            | 4 ->
                (pick(k)(wrap(k)("p"))(n), 4)
            | _ ->
                (wrap(same(k))("q"), 5))

let texts (n: Int) =
    (let t = str(n)
    in
        if n % 3 == 0
        then (mk(t), t)
        else
            if n % 3 == 1
            then (mk(t + "+"), t + "a")
            else (mk("c"), t))

let recs (n: Int) =
    (let k =
        n
        |> str
        |> mk
    in
        if n % 2 == 0
        then Rec(run = wrap(k)("r"), mark = n)
        else Rec(run = k, mark = n))

let maybes (n: Int) =
    (let k =
        n
        |> str
        |> mk
    in
        if n % 3 == 0
        then
            "m"
            |> wrap(k)
            |> Some
        else
            if n % 3 == 1
            then Some(k)
            else None)

let lists (n: Int) =
    (let k =
        n
        |> str
        |> mk
    in
        if n % 2 == 0
        then [wrap(k)("l"), wrap(k)("L")]
        else [k, k])

let captured (n: Int) =
    (let k =
        n
        |> str
        |> mk
    in
        if n % 2 == 0
        then (wrap(k)("c"), 1)
        else
            (given (u: Unit) -> k(u) + "C", 2))

let recursive chain (n: Int) =
    if n <= 0
    then []
    else
        (let k =
            n
            |> str
            |> mk
        in
            if n % 3 == 0
            then (wrap(k)("h"), 1)
            else
                if n % 3 == 1
                then (k, 2)
                else (same(k), 3)) :: chain(n - 1)

let recursive grow (n: Int) (acc: List((Unit -> Str, Int))) =
    if n <= 0
    then acc
    else
        let k =
            n
            |> str
            |> mk
        in
            if n % 2 == 0
            then grow(n - 1)((wrap(k)("g"), n) :: acc)
            else grow(n - 1)((k, n) :: acc)

let recursive run (fs: List((Unit -> Str, Int))) (acc: Str) =
    match fs with
        | [] -> acc
        | (f, n) :: rest -> run(rest)(acc + f(Unit) + Ashes.Text.fromInt(n) + ",")

let recursive runList (fs: List(Unit -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> runList(rest)(acc + f(Unit) + ",")

let once (n: Int) =
    (let a = arms(n)
    in
        let (tf, tt) = texts(n)
        in
            let r = recs(n)
            in
                let m = maybes(n)
                in
                    let l = lists(n)
                    in
                        let c = captured(n)
                        in
                            let h = chain(n)
                            in
                                let g = grow(n)([])
                                in
                                    let (pt, _) =
                                        n
                                        |> str
                                        |> packText
                                    in
                                        let z = noise(30)("")
                                        in
                                            run([a, c])("") + tf(Unit) + tt + r.run(Unit) + (match m with
                                                | Some(f) -> f(Unit)
                                                | None -> "-") + runList(l)("") + run(h)("") + run(g)("") + pt + Ashes.Text.fromInt(z))

let recursive lp (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        lp(i - 1)(acc + Ashes.Text.length(once(i % 7)))

Ashes.IO.print(once(1) + " " + once(3) + " " + once(4) + " " + Ashes.Text.fromInt(lp(100)(0)) + usedThunk(0))
