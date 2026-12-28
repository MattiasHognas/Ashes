// expect: word12~word4word1210,word100word101.word12word20.word12word20.word12word20.,word12word20.word8word4word5.word4word5.word8/word71word8/word71,word12word20.word4word12word20.word5word12word20.;word9~word3word98,word3.word3.word3.word9word15.,word9word15.word7word8/word71word8/word71word8/word71word8/word71,word9word15.word3word9word15.word5word9word15.;word6~word2word66,word100word101.word6word10.word6word10.word6word10.,word6word10.word6word4word5.word4word5.word8/word71word8/word71,word6word10.word2word6word10.word5word6word10.;word3~word1word34,word1.word1.word1.word3word5.,word3word5.word5word8/word71word8/word71word8/word71word1word4word5.,word3word5.word1word3word5.word5word3word5.;word4word5.word8/word71word100word101.
// A function applies the function it received to two arguments: the closure between the two holds a list or a
// variant with a closure, and goes when the function returns, its result holding references of its own.
type Shape =
    | Named(Str, Int -> Str)
    | Many(List(Str))
    | Hollow

let tx (i: Int) = "word" + Ashes.Text.fromInt(i)

let recursive joined xs =
    match xs with
        | [] -> "."
        | x :: rest -> x + joined(rest)

let make (i: Int) =
    if i % 2 == 0
    then Many([tx(i), tx(i + 1)])
    else
        let t = tx(i)
        in
            Named(tx(i + 1))(given (x) -> t + Ashes.Text.fromInt(x))

let show a =
    match a with
        | Named(s, f) -> s + "/" + f(1)
        | Many(xs) -> joined(xs)
        | Hollow -> "-"

let kept = make(4)

let named = make(7)

let words = [tx(100), tx(101)]

let program (i: Int) (st: Shape) =
    if i % 2 == 0
    then kept
    else named

let third (i: Int) (j: Int) (st: Shape) =
    if i % 2 == j % 2
    then kept
    else named

let wordsOf (i: Int) (st: List(Str)) =
    if i % 2 == 0
    then words
    else st

let holding (xs: List(Str)) (c: Shape) =
    given (i: Int) ->
        given (st: List(Str)) ->
            if i % 2 == 0
            then xs
            else st

let picks (xs: List(Str)) =
    given (i: Int) ->
        given (u: Int) ->
            match xs with
                | a :: _ ->
                    if i == u
                    then a
                    else tx(i)
                | [] -> "none"

let clos (xs: List(Str)) =
    given (i: Int) ->
        given (u: Int) ->
            given (v: Int) -> joined(xs) + tx(i + u + v)

let pairs (xs: List(Str)) =
    given (i: Int) ->
        given (u: Int) ->
            (xs, tx(i), given (v: Int) -> joined(xs) + tx(v))

let size (xs: List(Str)) =
    given (i: Int) ->
        given (u: Int) -> Ashes.Collection.List.length(xs) + i + u

let through f i st = f(i)(st)

let through3 f i j st = f(i)(j)(st)

let strOf f (i: Int) = f(i)(i) + "~"

let strAsIs f (i: Int) = f(i)(i + 1) + ""

let bare (f: Int -> Int -> Str) (i: Int) = f(i)(i)

let intOf (f: Int -> Int -> Int) (i: Int) = f(i)(i)

let listOf (f: Int -> List(Str) -> List(Str)) (i: Int) = f(i)([tx(i)])

let closOf (f: Int -> Int -> Int -> Str) (i: Int) = f(i)(3)

let shapeOf (f: Int -> Shape -> Shape) (i: Int) = f(i)(Hollow)

let branchy f (i: Int) =
    if i % 3 == 0
    then f(i)(Hollow)
    else
        match f(i + 1)(Hollow) with
            | Many(xs) -> Many(tx(i) :: xs)
            | other -> other

let pairOf f (i: Int) =
    match f(i)(2) with
        | (xs, s, g) -> joined(xs) + s + g(5)

let partOf f (i: Int) =
    match f(i)(2) with
        | (xs, s, g) -> xs

let twice f (i: Int) =
    (let a = f(i)([tx(i)])
    in
        let b = f(i + 1)(a)
        in b)

let recursive lp (i: Int) (acc: Str) =
    if i <= 0
    then acc
    else
        let xs = [tx(i * 3), tx(i * 5)]
        in
            let a =
                strOf(picks(xs))(i) + strAsIs(picks(xs))(i) + bare(picks(xs))(i) + Ashes.Text.fromInt(intOf(size(xs))(i))
            in
                let b =
                    joined(listOf(wordsOf)(i)) + joined(listOf(i
                    |> make
                    |> holding(xs))(i)) + joined(listOf(i
                    |> make
                    |> holding(xs)
                    |> through)(i)) + joined(twice(i + 1
                    |> make
                    |> holding(xs))(i))
                in
                    let c =
                        closOf(clos(xs))(i)(1) + show(shapeOf(program)(i)) + show(shapeOf(through(program))(i)) + show(shapeOf(through3(third)(i))(i + 1)) + show(branchy(program)(i))
                    in
                        let d =
                            pairOf(pairs(xs))(i) + joined(partOf(pairs(xs))(i))
                        in lp(i - 1)(acc + a + "," + b + "," + c + "," + d + ";")

Ashes.IO.print(lp(4)("") + show(kept) + show(named) + joined(words))
