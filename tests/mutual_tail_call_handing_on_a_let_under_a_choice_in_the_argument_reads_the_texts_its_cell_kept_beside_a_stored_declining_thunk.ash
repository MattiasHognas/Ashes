// expect: used! t900,t901/3893 t0,t900,t901/3893 t0,t900,t901/3893 t2,t0,t900,t901/3893 t998,t996..402/3893 t99998,t99996..40002/3893 ~ t900,t901/3893 t0,t900,t901/3893 t0,t900,t901/3893 t2,t0,t900,t901/3893 t998,t996..270/3893 t99998,t99996..26670/3893 ~ t900,t901/3893 t0,t900,t901/3893 t9,t1,t0,t900,t901/3893 t12,t4,t9,t1,t0,t900,t901/3893 t996,t1002..668/3893 t99996,t100002..66668/3893
// A `let` a member of a mutually recursive group hands to the next member under a choice written
// in the argument (`pong(i + 1)(n)(if i % 2 == 0 then a else st)`, a `match` the same, three
// members in a ring) is the next round's state on the rounds that pick it. The cell it builds
// holds a text matched out of a counted tuple the back edge releases, so it keeps a copy of its
// own. Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | first :: _ -> first
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i =
    if i % 5 == 4
    then []
    else [tx(i), tx(i + 1)]

let recursive ping i n st =
    if i == n
    then st
    else
        match (mk(i), tx(i)) with
            | (x, _) ->
                let a =
                    match x with
                        | h :: _ -> h :: st
                        | [] -> st
                in
                    pong(i + 1)(n)(if i % 2 == 0
                    then a
                    else st)
and pong i n st =
    if i == n
    then st
    else ping(i + 1)(n)(st)

let recursive matched i n st =
    if i == n
    then st
    else
        match (mk(i), tx(i)) with
            | (x, _) ->
                let a =
                    match x with
                        | h :: _ -> h :: st
                        | [] -> st
                in
                    matchedBack(i + 1)(n)(match i % 3 with
                        | 0 -> a
                        | 1 -> st
                        | _ -> a)
and matchedBack i n st =
    if i == n
    then st
    else matched(i + 1)(n)(st)

let recursive ringA i n st =
    if i >= n
    then st
    else
        match (mk(i), tx(i)) with
            | (x, _) ->
                let a =
                    match x with
                        | h :: _ -> h :: st
                        | [] -> st
                in
                    ringB(i + 1)(n)(if i % 2 == 0
                    then a
                    else st)
and ringB i n st =
    if i >= n
    then st
    else
        match (mk(i + 7), tx(i)) with
            | (x, t) ->
                let b =
                    match x with
                        | _ :: h :: _ -> h :: t :: st
                        | _ -> st
                in
                    ringC(i + 1)(n)(if i % 3 == 0
                    then st
                    else b)
and ringC i n st =
    if i >= n
    then st
    else ringA(i + 1)(n)(st)

let recursive count xs acc =
    match xs with
        | [] -> acc
        | _ :: rest -> count(rest)(acc + 1)

let recursive churn i acc =
    if i == 0
    then acc
    else
        churn(i - 1)(acc + Ashes.Text.byteLength(tx(i)))

let shown xs =
    (let busy = churn(1000)(0)
    in
        if count(xs)(0) > 12
        then
            match xs with
                | first :: second :: _ ->
                    first + "," + second + ".." + Ashes.Text.fromInt(count(xs)(0)) + "/" + Ashes.Text.fromInt(busy)
                | _ -> "short"
        else Ashes.Text.join(",")(xs) + "/" + Ashes.Text.fromInt(busy))

let all f =
    shown(900
    |> mk
    |> f(0)(0)) + " " + shown(900
    |> mk
    |> f(0)(1)) + " " + shown(900
    |> mk
    |> f(0)(2)) + " " + shown(900
    |> mk
    |> f(0)(6)) + " " + shown(900
    |> mk
    |> f(0)(1000)) + " " + shown(900
    |> mk
    |> f(0)(100000))

Ashes.IO.print(usedThunk(Unit) + " " + all(ping) + " ~ " + all(matched) + " ~ " + all(ringA))
