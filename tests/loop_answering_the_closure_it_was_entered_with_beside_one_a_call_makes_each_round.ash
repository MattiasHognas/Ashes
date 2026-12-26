// expect: begin! n2word1a.m3word1b.e2word1c.p2word1dt3.q2word1et3./n2word1a.m3word1b.e2word1c.200;n2word1a.zword1b.e1word1c.p2word1dt2.q2word1et2./n2word1a.zword1b.e1word1c.200;yword1a.yword1b.xword1c.xword1d.xword1e./yword1a.yword1b.xword1c.200;xword1a.xword1b.xword1c.yword1d.yword1e./xword1a.xword1b.xword1c.200;xword1g.yword1g.n2word1g.n2word1g.
// A loop has two or three closure parameters. A call makes the closure for one of them in every
// round, and the others take what stood beside it. What the loop answers is one of them, and with no
// rounds that is a closure it was entered with. In the last two loops a round brings a closure
// written in place, on every round or on every other one. The answer is called at once, bound and
// called after further allocations, and kept in a list. Nothing is live at the end.
let later f x =
    given (_u) -> f(x)

let storedThunks =
    [later(given (s: Str) -> s + "!")("begin"), later(given (s: Str) -> s + "?")("other")]

let firstThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            later(given (s: Str) -> s)("none")

let recursive words (i: Int) acc =
    if i <= 0
    then acc
    else words(i - 1)("word" + Ashes.Text.fromInt(i) :: acc)

let atop x xs = x :: xs

let labelled (name: Str) (ws: List(Str)) =
    (let all = atop(name)(ws)
    in
        given (k: Str) ->
            match all with
                | a :: b :: _ -> a + b + k
                | a :: _ -> a + k
                | [] -> "-")

let recursive older (i: Int) (a: Str -> Str) (b: Str -> Str) ws =
    if i <= 0
    then a
    else
        let next = labelled("n" + Ashes.Text.fromInt(i))(ws)
        in older(i - 1)(b)(next)(ws)

let recursive oldest (i: Int) (a: Str -> Str) (b: Str -> Str) (c: Str -> Str) ws =
    if i <= 0
    then a
    else
        oldest(i - 1)(b)(c)(labelled("m" + Ashes.Text.fromInt(i))(ws))(ws)

let recursive either (i: Int) (n: Int) (a: Str -> Str) (b: Str -> Str) ws =
    if i <= 0
    then
        if n % 2 == 0
        then a
        else b
    else
        let next = labelled("e" + Ashes.Text.fromInt(i))(ws)
        in either(i - 1)(n)(next)(a)(ws)

let recursive inPlace (i: Int) (t: Str) (a: Str -> Str) (b: Str -> Str) ws =
    if i <= 0
    then b
    else
        let next = labelled("p" + Ashes.Text.fromInt(i))(ws)
        in
            inPlace(i - 1)(t)(given (k: Str) -> next(k) + t)(a)(ws)

let recursive byTurns (i: Int) (t: Str) (a: Str -> Str) (b: Str -> Str) ws =
    if i <= 0
    then b
    else
        let next = labelled("q" + Ashes.Text.fromInt(i))(ws)
        in
            byTurns(i - 1)(t)(if i % 2 == 0
            then
                given (k: Str) -> next(k) + t
            else next)(a)(ws)

let entered (n: Int) =
    (let ws = words(3)([])
    in
        let t = "t" + Ashes.Text.fromInt(n)
        in
            older(n)(labelled("x")(ws))(labelled("y")(ws))(ws)("a") + "." + oldest(n)(labelled("x")(ws))(labelled("y")(ws))(labelled("z")(ws))(ws)("b") + "." + either(n)(n)(labelled("x")(ws))(labelled("y")(ws))(ws)("c") + "." + inPlace(n)(t)(labelled("x")(ws))(labelled("y")(ws))(ws)("d") + "." + byTurns(n)(t)(labelled("x")(ws))(labelled("y")(ws))(ws)("e") + ".")

let bound (n: Int) =
    (let ws = words(3)([])
    in
        let f =
            older(n)(labelled("x")(ws))(labelled("y")(ws))(ws)
        in
            let g =
                oldest(n)(labelled("x")(ws))(labelled("y")(ws))(labelled("z")(ws))(ws)
            in
                let h =
                    either(n)(n)(labelled("x")(ws))(labelled("y")(ws))(ws)
                in
                    let more = words(200)([])
                    in
                        f("a") + "." + g("b") + "." + h("c") + "." + Ashes.Text.fromInt(Ashes.Collection.List.length(more)))

let answered (n: Int) =
    (let ws = words(3)([])
    in
        older(n)(labelled("x")(ws))(labelled("y")(ws))(ws))

let recursive readAll (fs: List(Str -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> readAll(rest)(acc + f("g") + ".")

let recursive rounds (n: Int) (acc: Str) =
    if n < 0
    then acc
    else rounds(n - 1)(acc + entered(n) + "/" + bound(n) + ";")

Ashes.IO.print(firstThunk(0) + " " + rounds(3)("") + readAll([answered(0), answered(1), answered(2), answered(9)])(""))
