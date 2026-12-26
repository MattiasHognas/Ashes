// expect: t900:t900,t901/t902:c902x1,c902x2,t902,t903/k0 t900:t900,t901/t902:c902x1,c902x2,t902,t903/k0 t900:t900,t901/t902:c902x1,c902x2,t902,t903/k0 t900:t900,t901/t902:c902x1,c902x2,t902,t903/k0 t900:t900,t901/t902:c902x1,c902x2,t902,t903/k0 t900:t900,t901/t902:c902x1,c902x2,t902,t903/k0 # t0:t0/t900:t900/t900:t900,t901 t0:t0/t900:t900/t900:t900,t901 t0:t0/t900:t900,t901/t900:t900,t901 t0:t0/t900:t900,t901/t900:t900,t901 t0:t0/t900:t900,t901/t900:t900,t901 t0:t0/t900:t900/t900:t900,t901 # t1:t1/t0:t0/t0:t0 t1:t1/t0z:t0/t0:t0 t1:t1/lit:b,t0/t0:t0 t1:t1/t0:t0/t0:t0 t1:t1/t0:t0/t0:t0 t1:t1/t0:t0/t0:t0 # t2:t2/t1:t1/t1:t1 t2:t2/t1:t1/t1:t1 t2:t2/t1:t1/t1:t1 t2:t2/t1:t1/t1:t1 t2:t2/t1:t1/t1:t1 t2:t2/t1:t1/t1:t1 # t24:t24/t22:t22/t22:t22 t24:t24/t22:t22/t22:t22 t24:t24/t22:t22/t22:t22 t24:t24/t22:t22/t22:t22 t24:t24/t22:t22/t22:t22 t24:t24/t22:t22/t22:t22 # 1000 # 29483
// A loop hands itself a pair whose first part is a tuple built by a match, by an if inside one, by a
// let, or taken as it is on some rounds, over a text matched out of its other state; the pair's second
// part is a closure over that state, or a text. The state is replaced on most rounds. 0 to 25
// rounds, each result read after a thousand further allocations, and 200 more runs.
let tx i = "t" + Ashes.Text.fromInt(i)

let recursive churn k n acc =
    match n with
        | 0 -> acc
        | _ -> churn(k)(n - 1)("c" + Ashes.Text.fromInt(k) + "x" + Ashes.Text.fromInt(n) :: acc)

let ls i =
    if i % 5 == 4
    then []
    else churn(i)(i % 3)([tx(i), tx(i + 1)])

let cl s =
    given (u: Unit) -> s

let mk i = (tx(i), ls(i))

let show v =
    match v with
        | (s, js) -> s + ":" + Ashes.Text.join(",")(js)

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100), mk(i + 200)]

let recursive plain i n st k =
    if i == n
    then
        match k with
            | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)
    else
        let w = mks(i)
        in
            match w with
                | x :: _ ->
                    let a =
                        match x with
                            | (s, js) -> (s, [s])
                    in
                        plain(i + 1)(n)(a)((match st with
                            | (s, js) -> (s, [s]), given (j: Int) -> show(st)))
                | [] ->
                    plain(i + 1)(n)(st)((match st with
                        | (s, js) -> (s, [s]), given (j: Int) -> show(st)))

let recursive branched i n st k =
    if i == n
    then
        match k with
            | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)
    else
        let w = mks(i)
        in
            match w with
                | x :: _ ->
                    let a =
                        match x with
                            | (s, js) -> (s, [s])
                    in
                        branched(i + 1)(n)(a)((match st with
                            | (s, js) ->
                                if i % 2 == 0
                                then (s, [s])
                                else (s + "z", js), given (j: Int) -> show(st)))
                | [] ->
                    branched(i + 1)(n)(st)((match st with
                        | (s, js) ->
                            if i % 2 == 0
                            then (s, [s])
                            else (s + "z", js), given (j: Int) -> show(st)))

let recursive literal i n st k =
    if i == n
    then
        match k with
            | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)
    else
        let w = mks(i)
        in
            match w with
                | x :: _ ->
                    let a =
                        match x with
                            | (s, js) -> (s, [s])
                    in
                        literal(i + 1)(n)(a)((match st with
                            | (s, js) ->
                                if i % 2 == 0
                                then (s, js)
                                else ("lit", ["b", s]), given (j: Int) -> show(st)))
                | [] ->
                    literal(i + 1)(n)(st)((match st with
                        | (s, js) ->
                            if i % 2 == 0
                            then (s, js)
                            else ("lit", ["b", s]), given (j: Int) -> show(st)))

let recursive asItIs i n st k =
    if i == n
    then
        match k with
            | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)
    else
        let w = mks(i)
        in
            match w with
                | x :: _ ->
                    let a =
                        match x with
                            | (s, js) -> (s, [s])
                    in
                        asItIs(i + 1)(n)(a)((match st with
                            | (s, js) ->
                                if i % 2 == 0
                                then st
                                else (s, [s]), given (j: Int) -> show(st)))
                | [] ->
                    asItIs(i + 1)(n)(st)((match st with
                        | (s, js) ->
                            if i % 2 == 0
                            then st
                            else (s, [s]), given (j: Int) -> show(st)))

let recursive bound i n st k =
    if i == n
    then
        match k with
            | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)
    else
        let w = mks(i)
        in
            match w with
                | x :: _ ->
                    let a =
                        match x with
                            | (s, js) -> (s, [s])
                    in
                        bound(i + 1)(n)(a)((let p =
                            match st with
                                | (s, js) -> (s, js)
                        in p, given (j: Int) -> show(st)))
                | [] ->
                    bound(i + 1)(n)(st)((let p =
                        match st with
                            | (s, js) -> (s, js)
                    in p, given (j: Int) -> show(st)))

let recursive texts i n st k =
    if i == n
    then
        match k with
            | (a, f) -> show(st) + "/" + show(a) + "/" + f
    else
        let w = mks(i)
        in
            match w with
                | x :: _ ->
                    let a =
                        match x with
                            | (s, js) -> (s, [s])
                    in
                        texts(i + 1)(n)(a)((match st with
                            | (s, js) -> (s, [s]), show(st)))
                | [] ->
                    texts(i + 1)(n)(st)((match st with
                        | (s, js) -> (s, [s]), show(st)))

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let walk n =
    (let second =
        (mk(902), given (j: Int) -> "k0")
    in
        Ashes.Text.join(" ")([plain(0)(n)(mk(900))(second), branched(0)(n)(mk(900))(second), literal(0)(n)(mk(900))(second), asItIs(0)(n)(mk(900))(second), bound(0)(n)(mk(900))(second), texts(0)(n)(mk(900))((mk(902), "k0"))]))

let kept = [walk(0), walk(1), walk(2), walk(3), walk(25)]

let noise =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)))

Ashes.IO.print(Ashes.Text.join(" # ")(kept) + " # " + Ashes.Text.fromInt(noise) + " # " + Ashes.Text.fromInt(rounds(0)(0)))
