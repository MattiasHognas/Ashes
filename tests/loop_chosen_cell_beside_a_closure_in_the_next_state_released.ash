// expect: 0t0:t0,t1/2t1:t1,t1,t2/1t1:t1,t2|3t3:t3,t4/4t3:t3,t3,t4/3t3:t3,t4|t3:t3,t4/o:t2,t3/q|t6:t6,t7/t5:t5/q
// The next state is a pair of a cell a match answers and a closure. The cell holds a list built onto
// the matched one, or a pair written in a constructor; both are given back once the pair is copied.
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = (i, tx(i), [tx(i), tx(i + 1)])

let wrap i =
    if i % 4 == 0
    then None
    else Some((tx(i), [tx(i), tx(i + 1)]))

let show v =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js)

let showWrap v =
    match v with
        | Some((s, js)) -> s + ":" + Ashes.Text.join(",")(js)
        | None -> "N"

let recursive tuples i n st k =
    if i == n
    then
        match k with
            | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)
    else
        tuples(i + 1)(n)(if i % 3 == 0
        then mk(i)
        else st)((match st with
            | (c, s, js) -> (c + 1, s, s :: js), given (j: Int) -> show(st)))

let recursive wrapped i n st k =
    if i == n
    then
        match k with
            | (a, f) -> showWrap(st) + "/" + showWrap(a) + "/" + f(1)
    else
        wrapped(i + 1)(n)(wrap(i))((match st with
            | Some((s, js)) ->
                if i % 2 == 0
                then Some((s, [s]))
                else Some(("o", js))
            | None -> None, given (j: Int) -> "q"))

let k0 =
    given (j: Int) -> "k"

let shown =
    [tuples(0)(1)(mk(1))((mk(2), k0)), tuples(0)(5)(mk(1))((mk(2), k0)), wrapped(0)(4)(wrap(1))((wrap(2), k0)), wrapped(0)(7)(wrap(1))((wrap(2), k0))]

shown
|> Ashes.Text.join("|")
|> Ashes.IO.print
