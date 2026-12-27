// expect: 800
// An arm's post calls functions that top-level declarations name on the operation's argument after
// the resumed work (`r + Ashes.Collection.List.length(a)`, a function of the program's own, and a
// top-level partial application), and the performer binds the argument, a counted list, with a
// `let` whose scope ends before the handle folds its posts. The post owns a reference to the list
// and shares the functions' closures, which live as long as the program. Over 20 handled rounds
// of sixteen performs.
capability Op =
    | op : List(Int) -> Unit
    | own : List(Int) -> Unit

let plus (x: Int) (y: Int) = x + y

let bump = plus(0)

let recursive count xs =
    match xs with
        | [] -> 0
        | _ :: rest -> 1 + count(rest)

let recursive mk i =
    if i < 0
    then mk(-i)
    else [i, i + 1]

let step i =
    (let m = mk(i)
    in
        let u = Op.op(m)
        in
            let w = Op.own(m)
            in 1)

let recursive loop i n acc =
    if i == n
    then acc
    else loop(i + 1)(n)(acc + step(i) + step(i + 1))

let recursive rounds i acc =
    if i == 20
    then acc
    else
        rounds(i + 1)(acc + (handle loop(0)(4)(0) with
            | Op.op(a) ->
                match resume(Unit) with
                    | r -> r + Ashes.Collection.List.length(a)
            | Op.own(a) ->
                match resume(Unit) with
                    | r -> bump(r + count(a))
            | return(r) -> r))

0
|> rounds(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
