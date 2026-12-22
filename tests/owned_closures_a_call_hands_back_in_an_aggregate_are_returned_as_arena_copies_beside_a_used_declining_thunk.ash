// expect: used! 6 q1! 6 4hp1!2hp1! 10 36 0 145 296 15728571
// Closures a function owns handed back inside an aggregate by a call: a list (`let p = [pairUp,
// pairUp] in same(p)`), a tuple of two, one closure twice, a tuple in a constructor, a closure
// beside another function's kept one, a string read out of a closure's environment, and a list
// built cell by cell. The result reached the owned slots and nothing released them. The function
// returns a copy holding none of the closures and releases every slot. Kept results are read after
// 1,000 further allocations; 0, 1, 2 and 100,000 rounds. Beside a used declining thunk.
type Held(a) =
    | Held(Str, a)
    | Empty

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let tagOf (xs: List(Str)) =
    match xs with
        | h :: _ -> h + "!"
        | [] -> "none"

let same q = q

let listed (xs: List(Str)) =
    (let tag = tagOf(xs)
    in
        let pairUp x = (x + x, tag)
        in
            let p = [pairUp, pairUp]
            in same(p))

let paired (xs: List(Str)) =
    (let tag = tagOf(xs)
    in
        let pairUp x = (x + x, tag)
        in
            let p = (pairUp, pairUp)
            in same(p))

let wrapped (xs: List(Str)) =
    (let tag = tagOf(xs)
    in
        let pairUp x = (x + x, tag)
        in
            let p = (pairUp, 1)
            in
                p
                |> same
                |> Held("h"))

let readOut q =
    match q with
        | (f, n) ->
            match f(n) with
                | (_, t) -> Held(t)((f, n))

let textOut (xs: List(Str)) =
    (let tag = tagOf(xs)
    in
        let pairUp (x: Int) = (x + x, tag)
        in
            let p = (pairUp, 1)
            in readOut(p))

let mk (tag: Str) (x: Int) = x + Ashes.Text.byteLength(tag)

let twice (n: Int) =
    (let f =
        "t" + Ashes.Text.fromInt(n)
        |> mk
        |> same
    in same((f, f)))

let besideKept other (n: Int) =
    (let f =
        "b" + Ashes.Text.fromInt(n)
        |> mk
        |> same
    in same([f, other, f]))

let recursive many (n: Int) =
    if n == 0
    then []
    else
        let f =
            n
            |> Ashes.Text.fromInt
            |> mk
            |> same
        in f :: many(n - 1)

let recursive total fs (acc: Int) =
    match fs with
        | f :: rest -> total(rest)(acc + f(1))
        | [] -> acc

let first2 (n: Int) fs =
    match fs with
        | f :: g :: _ ->
            match (f(n), g(n)) with
                | ((a, s), (b, t)) -> a + b + Ashes.Text.byteLength(s + t)
        | _ -> 0

let ofPair (n: Int) p =
    match p with
        | (f, g) ->
            match (f(n), g("x")) with
                | ((a, s), (b, t)) -> a + Ashes.Text.byteLength(b + s + t)

let ofHeld (n: Int) h =
    match h with
        | Held(s, (f, k)) ->
            match f(n) with
                | (a, t) -> Ashes.Text.fromInt(a * k) + s + t
        | Empty -> ""

let one (n: Int) =
    (let k = Ashes.Text.fromInt(n % 10)
    in
        let shared = mk("kk" + k)
        in
            let l = besideKept(shared)(n % 10)
            in
                first2(n % 7)(listed([k])) + ofPair(n % 7)(paired([k])) + Ashes.Text.byteLength(ofHeld(n % 7)(wrapped([k])) + ofHeld(1)(textOut([k]))) + total(l)(0) + shared(100) + (match twice(n % 10) with
                    | (f, g) -> f(1) + g(2)))

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else loop(n - 1)(acc + one(n))

let keptText = textOut(["q" + Ashes.Text.fromInt(1)])

let keptWrapped = wrapped(["p" + Ashes.Text.fromInt(1)])

let keptList =
    besideKept(mk("abc"))(1)

let keptTwice = twice(1)

let s = noise(1000)([])

match (keptText, keptTwice) with
    | (Held(t, _), (f, g)) ->
        Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(f(1) + g(1)) + " " + t + " " + Ashes.Text.fromInt(f(1) + g(1)) + " " + ofHeld(2)(keptWrapped) + ofHeld(1)(keptWrapped) + " " + Ashes.Text.fromInt(total(keptList)(s - 1000)) + " " + Ashes.Text.fromInt(total(many(15))(0)) + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100000)(0)))
    | _ -> Ashes.IO.print("empty")
