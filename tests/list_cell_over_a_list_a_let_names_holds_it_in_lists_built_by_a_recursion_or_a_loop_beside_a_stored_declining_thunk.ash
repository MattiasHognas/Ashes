// expect: s4s4s3s2s1,s3s3s2s1,s2s2s1,s1s1,s4s4s3s2s1,s4s3s2s1,ls4s3s2s1,s3s3s2s1,s3s2s1,ls3s2s1,s2s2s1,s2s1,ls2s1,s1s1,s1,ls1,s4s4s3s2s1,s3s2s1,,s1s1,s4s4s3s2s1,s3s3s2s1,s2s2s1,s1s1,s4s4s4s3s2s1,s3s3s3s2s1,s2s2s2s1,s1s1s1,s1,os1,s2s2s1,,o,s4s1,s4s4s3s2s1111 18991used!
// A cell over a list a let names (`let ts = make(n) in t :: ts`) is an element of a list a recursive
// function builds or a loop gathers: alone, in Some(..), in a pair beside a closure, three times in one
// tuple, in one arm of a choice, twice in one step. Short fresh lists a hundred times, read after
// other strings were built.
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

let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let recursive make (n: Int) =
    if n <= 0
    then []
    else str(n) :: make(n - 1)

let recursive names (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> names(rest)(acc + x)

let mk (t: Str) =
    given (u: Unit) -> t

let recursive plain (n: Int) =
    if n <= 0
    then []
    else
        (let t = str(n)
        in
            let ts = make(n)
            in t :: ts) :: plain(n - 1)

let recursive shared (n: Int) =
    if n <= 0
    then []
    else
        (let ts = make(n)
        in (str(n) :: ts, ts, "l" :: ts)) :: shared(n - 1)

let recursive chosen (n: Int) =
    if n <= 0
    then []
    else
        (let ts = make(n)
        in
            if n % 3 == 0
            then ts
            else
                if n % 3 == 1
                then str(n) :: ts
                else []) :: chosen(n - 1)

let recursive somes (n: Int) =
    if n <= 0
    then []
    else
        (let t = str(n)
        in
            let ts = make(n)
            in Some(t :: ts)) :: somes(n - 1)

let recursive withClosure (n: Int) =
    if n <= 0
    then []
    else
        (let t = str(n)
        in
            let ts = make(n)
            in (mk(t), t :: ts)) :: withClosure(n - 1)

let recursive gather (n: Int) (acc: List(List(Str))) =
    if n <= 0
    then acc
    else
        let ts = make(n % 3)
        in
            if n % 2 == 0
            then gather(n - 1)((str(n) :: ts) :: acc)
            else gather(n - 1)(ts :: ("o" :: ts) :: acc)

let oneList (n: Int) =
    (let ts = make(n)
    in str(n) :: ts)

let recursive noise (n: Int) (acc: Str) =
    if n <= 0
    then Ashes.Text.length(acc)
    else noise(n - 1)(acc + str(n))

let recursive all (xss: List(List(Str))) (acc: Str) =
    match xss with
        | [] -> acc
        | xs :: rest -> all(rest)(acc + names(xs)("") + ",")

let recursive allThree (xss: List((List(Str), List(Str), List(Str)))) (acc: Str) =
    match xss with
        | [] -> acc
        | (a, b, c) :: rest -> allThree(rest)(acc + all([a, b, c])(""))

let recursive allSome (xss: List(Maybe(List(Str)))) (acc: Str) =
    match xss with
        | [] -> acc
        | Some(xs) :: rest -> allSome(rest)(acc + names(xs)("") + ",")
        | None :: rest -> allSome(rest)(acc + "-,")

let recursive allPairs (xss: List((Unit -> Str, List(Str)))) (acc: Str) =
    match xss with
        | [] -> acc
        | (f, xs) :: rest -> allPairs(rest)(acc + f(Unit) + names(xs)("") + ",")

let once (n: Int) =
    (let a = plain(n)
    in
        let c = shared(n)
        in
            let d = chosen(n)
            in
                let e = somes(n)
                in
                    let f = withClosure(n)
                    in
                        let g = gather(n)([])
                        in
                            let i = oneList(n)
                            in
                                let z = noise(40)("")
                                in all(a)("") + allThree(c)("") + all(d)("") + allSome(e)("") + allPairs(f)("") + all(g)("") + names(i)("") + Ashes.Text.fromInt(z))

let recursive lp (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        lp(i - 1)(acc + Ashes.Text.length(once(i % 7)))

Ashes.IO.print(once(4) + " " + Ashes.Text.fromInt(lp(100)(0)) + usedThunk(0))
