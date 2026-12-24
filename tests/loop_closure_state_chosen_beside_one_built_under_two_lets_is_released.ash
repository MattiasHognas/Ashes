// expect: t5/t5 t5t1t2t4/t5t1t2 t5t1t2t4/t5t1t2 1539 2553 2667
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let show v = v(Unit)

let recursive twice i n st k =
    if i == n
    then st(Unit) + "/" + k(1)
    else
        let r =
            if i % 3 == 0
            then st
            else
                let x = tx(i)
                in
                    let s = st(Unit)
                    in
                        given (u: Unit) -> s
        in
            if i % 3 == 2
            then twice(i + 1)(n)(r)(k)
            else
                twice(i + 1)(n)(r)(given (j: Int) -> st(Unit))

let recursive shown i n st k =
    if i == n
    then st(Unit) + "/" + k(1)
    else
        let r =
            if i % 3 == 0
            then st
            else
                let x =
                    i
                    |> tx
                    |> cl
                in
                    let s = st(Unit) + x(Unit)
                    in
                        given (u: Unit) -> s
        in
            if i % 3 == 2
            then shown(i + 1)(n)(r)(k)
            else
                shown(i + 1)(n)(r)(given (j: Int) ->
                    show(let s = st(Unit)
                    in
                        given (u: Unit) -> s))

let recursive once i n st k =
    if i == n
    then st(Unit) + "/" + k(1)
    else
        let r =
            if i % 3 == 0
            then st
            else
                let x = tx(i)
                in
                    let s = st(Unit)
                    in
                        given (u: Unit) -> s + x
        in
            once(i + 1)(n)(r)(given (j: Int) -> st(Unit))

let recursive rounds f i acc =
    if i == 200
    then acc
    else
        rounds(f)(i + 1)(acc + Ashes.Text.byteLength(f(i % 7)(i)))

let total f =
    0
    |> rounds(f)(0)
    |> Ashes.Text.fromInt

let start i =
    i
    |> tx
    |> cl

Ashes.IO.print(twice(0)(5)(start(5))(given (j: Int) -> "k0") + " " + shown(0)(5)(start(5))(given (j: Int) -> "k0") + " " + once(0)(5)(start(5))(given (j: Int) -> "k0") + " " + total(given (n) ->
    given (i) ->
        twice(0)(n)(start(i))(given (j: Int) -> "k0")) + " " + total(given (n) ->
    given (i) ->
        shown(0)(n)(start(i))(given (j: Int) -> "k0")) + " " + total(given (n) ->
    given (i) ->
        once(0)(n)(start(i))(given (j: Int) -> "k0")))
