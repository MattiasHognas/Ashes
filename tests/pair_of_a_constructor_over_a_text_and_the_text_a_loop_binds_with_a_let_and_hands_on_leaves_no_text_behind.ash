// expect: 1234567912345679200 12345680,1234568012345680200 1234568112345681200 1234568212345682200 1234568312345683200 1234568412345684200 1234568512345685200 | 1234567912345679200 12345680,1234568012345680200 1234568112345681200 1234568212345682200 1234568312345683200 1234568412345684200 1234568512345685200 | 12345679011234567901200 1234568001,12345680011234568001200 1234568101,1234568101,aq200 1234568212345682200 1234568312345683200 12345684011234568401200 12345685011234568501200 | 1234567901234512345679012345200 12345680012345,1234568001234512345680012345200 1234568101234512345681012345200 1234568212345682200 1234568312345683200 1234568401234512345684012345200 1234568501234512345685012345200 | 922
// A loop binds a pair of a constructor over a text matched out of its state, and the text itself, to
// a let on every round, and hands the pair on: as the state's second part, on some rounds only, or
// a part of it inside the next round's state. The constructor differs between two arms, holds the
// text twice, or is bound by a let of its own. The exit answers the pair or the one before it. 0, 1,
// 3, 6 and 40 rounds, with allocations between the answer and its use.
type R =
    | Name(Str)
    | Two(Str, List(Str))
    | Over(Maybe(Str))

let recursive cells n acc =
    if n == 0
    then acc
    else
        cells(n - 1)(Name(Ashes.Text.fromInt(n + 100000)) :: acc)

let recursive joined (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> joined(rest)(acc + "," + x)

let show a =
    match a with
        | Name(s) -> s
        | Two(s, js) -> s + joined(js)("")
        | Over(Some(s)) -> "over " + s
        | Over(None) -> "none"

let recursive showAll xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> showAll(rest)(acc + show(x) + ";")

let next (r: Str) (i: Int) = r + Ashes.Text.fromInt(i)

let recursive heldPair i n last kept =
    match last with
        | (r, _) ->
            let w = (Name(r), r)
            in
                if i == n
                then
                    if i % 2 == 0
                    then w
                    else kept
                else heldPair(i + 1)(n)((next(r)(i), cells(1)([])))(w)

let recursive holdsTwice i n last kept =
    match last with
        | (r, rs) ->
            let w = (Two(r)([r]), r)
            in
                if i == n
                then
                    if i % 2 == 0
                    then w
                    else kept
                else holdsTwice(i + 1)(n)((next(r)(i), cells(1)([])))(w)

let recursive oneOfTwo i n last kept =
    match last with
        | (r, rs) ->
            let w =
                if i % 3 == 0
                then (Name(r), r)
                else (Two(r)([r, "a"]), "q")
            in
                if i == n
                then
                    if i % 2 == 0
                    then w
                    else kept
                else oneOfTwo(i + 1)(n)((next(r)(i), cells(1)([])))(w)

let recursive stateOfPart i n last kept =
    match last with
        | (r, rs) ->
            let w = (Name(r), r)
            in
                if i == n
                then
                    if i % 2 == 0
                    then w
                    else kept
                else
                    stateOfPart(i + 1)(n)((show(match w with
                        | (c, _) -> c), [Name(r)]))(w)

let recursive partInList i n last kept =
    match last with
        | (r, rs) ->
            let w = (Name(r), r)
            in
                if i == n
                then
                    if i % 2 == 0
                    then w
                    else kept
                else
                    partInList(i + 1)(n)((r, match w with
                        | (c, _) -> [c]))(w)

let recursive someRounds i n last kept =
    match last with
        | (r, rs) ->
            let w = (Name(r), r)
            in
                if i == n
                then
                    if i % 2 == 0
                    then w
                    else kept
                else
                    someRounds(i + 1)(n)((next(r)(i), cells(1)([])))(if i % 2 == 0
                    then w
                    else kept)

let recursive namedPart i n last kept =
    match last with
        | (r, rs) ->
            let c = Name(r)
            in
                let w = (c, r)
                in
                    if i == n
                    then
                        if i % 2 == 0
                        then w
                        else kept
                    else namedPart(i + 1)(n)((next(r)(i), cells(1)([])))(w)

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)((acc + Ashes.Text.byteLength(joined([Ashes.Text.fromInt(n + 7000000), "pad"])(""))) % 1000)

let start (k: Int) = (Ashes.Text.fromInt(k + 12345678), [])

let first = (Name("one"), "two")

let used a =
    (let z = churn(100)(0)
    in
        (match a with
            | (x, y) -> show(x) + y) + Ashes.Text.fromInt(z))

let one (n: Int) =
    used(heldPair(0)(n)(start(1))(first)) + " " + used(holdsTwice(0)(n)(start(2))(first)) + " " + used(oneOfTwo(0)(n)(start(3))(first)) + " " + used(stateOfPart(0)(n)(start(4))(first)) + " " + used(partInList(0)(n)(start(5))(first)) + " " + used(someRounds(0)(n)(start(6))(first)) + " " + used(namedPart(0)(n)(start(7))(first))

Ashes.IO.print(one(0) + " | " + one(1) + " | " + one(3) + " | " + one(6) + " | " + Ashes.Text.fromInt(40
|> one
|> Ashes.Text.byteLength))
