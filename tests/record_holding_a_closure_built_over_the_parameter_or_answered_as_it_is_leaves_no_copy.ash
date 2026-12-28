// expect: 2262 1390 14669
// A function answers a record holding a closure: one arm builds it over the argument, the other
// answers the argument itself. The arm answering the argument makes a copy the caller owns, and the
// record of the other arm is copied beside it, so the caller gets one reference either way, also
// where such results are handed through further functions that update them.
type Fn =
    | call: Int -> Str
    | label: Str

type Two =
    | first: Fn
    | second: Str -> Str
    | tag: Str

let tx i = "t" + Ashes.Text.fromInt(i)

let ls i =
    if i % 5 == 0
    then []
    else [tx(i), tx(i + 1), tx(i + 2)]

let step i (st: Fn) =
    match ls(i) with
        | s :: js ->
            let x =
                Fn(call = given (k) -> s + Ashes.Text.fromInt(k) + Ashes.Text.join(",")(js), label = s)
            in st with call = x.call
        | [] -> st

let both i (st: Fn) =
    match ls(i) with
        | s :: _ ->
            Fn(call = given (k) -> st.call(k) + s, label = st.label + s)
        | [] -> st

let nested i (two: Two) =
    if i % 3 == 0
    then two
    else two with first = step(i)(two.first)

let callFirst (two: Two) k =
    (let f = two.first
    in f.call(k))

let recursive run i n st acc =
    if i == n
    then acc + Ashes.Text.byteLength(st.label)
    else
        let one =
            step(i)(Fn(call = given (k) -> "z" + tx(k), label = tx(i)))
        in
            let two = both(i)(one)
            in
                let three =
                    nested(i)(Two(first = one, second = given (u) -> u + tx(i), tag = tx(i)))
                in run(i + 1)(n)(st)(acc + Ashes.Text.byteLength(two.call(i) + one.call(i) + callFirst(three)(i) + three.second("q") + three.tag))

let read (st: Fn) k = st.call(k)

let onlyRead i (st: Fn) =
    match ls(i) with
        | s :: _ ->
            Fn(call = given (k) -> st.call(k), label = st.label + s)
        | [] -> st

let recursive each (f: Int -> Fn -> Fn) i n acc =
    if i == n
    then acc
    else
        let two =
            f(i)(Fn(call = given (k) -> "z" + tx(k), label = tx(i)))
        in
            each(f)(i + 1)(n)(acc + Ashes.Text.byteLength(read(two)(i)))

let chained =
    run(0)(300)(step(1)(Fn(call = given (k) -> "z", label = "l")))(0)

Ashes.IO.print(Ashes.Text.fromInt(each(both)(0)(300)(0)) + " " + Ashes.Text.fromInt(each(onlyRead)(0)(300)(0)) + " " + Ashes.Text.fromInt(chained))
