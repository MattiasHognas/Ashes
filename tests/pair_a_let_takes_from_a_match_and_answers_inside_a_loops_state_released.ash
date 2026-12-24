// expect: t900:t900,t901/t900:t900,t901/t900:t900,t901 | t19:t19,t20/t18:t18,t19/t18:t18,t19 | t900:t900,t901/t900:t900,t901/t900:t900,t901 | t900:t900,t901/t19:t900,t901/t900:t900,t901 | t900:t900,t901/t900:t900,t901/t900:t900,t901
// A loop's successor holds a pair that a let took from a match on the state and answers under its own name, under another, or with a new text in it, beside a closure over the state.
let tx i = "t" + Ashes.Text.fromInt(i)

let show v =
    match v with
        | (s, js) -> s + ":" + Ashes.Text.join(",")(js)

let mk i = (tx(i), [tx(i), tx(i + 1)])

let finish st k =
    match k with
        | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)

let recursive named i n st k =
    if i == n
    then finish(st)(k)
    else
        named(i + 1)(n)(st)((let p =
            match st with
                | (s, js) -> (s, js)
        in p, given (j: Int) -> show(st)))

let recursive replaced i n st k =
    if i == n
    then finish(st)(k)
    else
        replaced(i + 1)(n)(mk(i))((let p =
            match st with
                | (s, js) -> (s, js)
        in p, given (j: Int) -> show(st)))

let recursive renamed i n st k =
    if i == n
    then finish(st)(k)
    else
        renamed(i + 1)(n)(st)((let p =
            match st with
                | (s, js) -> (s, js)
        in
            let q = p
            in q, given (j: Int) -> show(st)))

let recursive partlyNew i n st k =
    if i == n
    then finish(st)(k)
    else
        partlyNew(i + 1)(n)(st)((let p =
            let u = tx(i)
            in
                match st with
                    | (s, js) -> (u, js)
        in p, given (j: Int) -> show(st)))

let recursive chosen i n st k =
    if i == n
    then finish(st)(k)
    else
        chosen(i + 1)(n)(st)((let p =
            if i % 2 == 0
            then
                match st with
                    | (s, js) -> (s, js)
            else st
        in p, given (j: Int) -> show(st)))

let first =
    (mk(902), given (j: Int) -> "k0")

[named(0)(20)(mk(900))(first), replaced(0)(20)(mk(900))(first), renamed(0)(20)(mk(900))(first), partlyNew(0)(20)(mk(900))(first), chosen(0)(20)(mk(900))(first)]
|> Ashes.Text.join(" | ")
|> Ashes.IO.print
