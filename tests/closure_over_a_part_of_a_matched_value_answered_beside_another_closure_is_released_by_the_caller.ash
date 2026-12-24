// expect: t9 t8 t14 t6 t5 t4 t10 t2 t1 /113/113/113/113/t105+t205 t104+t204 t10 t102+t202 t101+t201 /258/113/113/113/258
let tx i = "t" + Ashes.Text.fromInt(i)

type Box =
    | Box(Str, Str)
    | Empty

let sh (v: Str) = v

let show (v: Int -> Str) =
    0
    |> v
    |> sh

let showAll (v: Int -> List(Str)) =
    0
    |> v
    |> Ashes.Text.join("+")

let pair (i: Int) = (tx(i), tx(i + 100))

let texts (i: Int) =
    if i % 4 == 3
    then []
    else [tx(i), tx(i + 100), tx(i + 200)]

let boxed (i: Int) =
    if i % 4 == 3
    then Empty
    else
        i + 100
        |> tx
        |> Box(tx(i))

let maybe (i: Int) =
    if i % 4 == 3
    then None
    else
        i
        |> tx
        |> Some

let tupleOwned (i: Int) (st: Int -> Str) =
    if i % 4 == 3
    then
        given (u: Int) -> tx(i + 7)
    else
        match pair(i) with
            | (x, _) ->
                given (u: Int) -> x

let tupleParam (i: Int) (st: Int -> Str) =
    if i % 4 == 3
    then st
    else
        match pair(i) with
            | (x, _) ->
                given (u: Int) -> x

let tupleRenamed (i: Int) (st: Int -> Str) =
    if i % 4 == 3
    then st
    else
        match pair(i) with
            | (x, _) ->
                match x with
                    | y ->
                        given (u: Int) -> y

let headOwned (i: Int) (st: Int -> Str) =
    match texts(i) with
        | x :: _ ->
            match x with
                | y ->
                    given (u: Int) -> y
        | [] ->
            given (u: Int) -> tx(i + 7)

let headParam (i: Int) (st: Int -> Str) =
    match texts(i) with
        | x :: _ ->
            match x with
                | y ->
                    given (u: Int) -> y
        | [] -> st

let tailOwned (i: Int) (st: Int -> List(Str)) =
    match texts(i) with
        | _ :: x ->
            match x with
                | y ->
                    given (u: Int) -> y
        | [] ->
            given (u: Int) -> [tx(i + 7)]

let tailParam (i: Int) (st: Int -> List(Str)) =
    match texts(i) with
        | _ :: x ->
            match x with
                | y ->
                    given (u: Int) -> y
        | [] -> st

let boxOwned (i: Int) (st: Int -> Str) =
    match boxed(i) with
        | Box(x, _) ->
            match x with
                | y ->
                    given (u: Int) -> y
        | Empty ->
            given (u: Int) -> tx(i + 7)

let someParam (i: Int) (st: Int -> Str) =
    match maybe(i) with
        | Some(x) ->
            match x with
                | y ->
                    given (u: Int) -> y
        | None -> st

let recursive run step (i: Int) (st: Int -> Str) (acc: Str) =
    if i == 0
    then acc
    else
        run(step)(i - 1)(st)(acc + show(step(i)(st)) + " ")

let recursive runAll step (i: Int) (st: Int -> List(Str)) (acc: Str) =
    if i == 0
    then acc
    else
        runAll(step)(i - 1)(st)(acc + showAll(step(i)(st)) + " ")

let recursive tupleOwnedRun (i: Int) (st: Int -> Str) (acc: Str) =
    if i == 0
    then acc
    else
        tupleOwnedRun(i - 1)(st)(acc + show(tupleOwned(i)(st)) + " ")

let recursive tupleParamRun (i: Int) (st: Int -> Str) (acc: Str) =
    if i == 0
    then acc
    else
        tupleParamRun(i - 1)(st)(acc + show(tupleParam(i)(st)) + " ")

let recursive tupleRenamedRun (i: Int) (st: Int -> Str) (acc: Str) =
    if i == 0
    then acc
    else
        tupleRenamedRun(i - 1)(st)(acc + show(tupleRenamed(i)(st)) + " ")

let recursive headOwnedRun (i: Int) (st: Int -> Str) (acc: Str) =
    if i == 0
    then acc
    else
        headOwnedRun(i - 1)(st)(acc + show(headOwned(i)(st)) + " ")

let recursive headParamRun (i: Int) (st: Int -> Str) (acc: Str) =
    if i == 0
    then acc
    else
        headParamRun(i - 1)(st)(acc + show(headParam(i)(st)) + " ")

let recursive tailOwnedRun (i: Int) (st: Int -> List(Str)) (acc: Str) =
    if i == 0
    then acc
    else
        tailOwnedRun(i - 1)(st)(acc + showAll(tailOwned(i)(st)) + " ")

let recursive tailParamRun (i: Int) (st: Int -> List(Str)) (acc: Str) =
    if i == 0
    then acc
    else
        tailParamRun(i - 1)(st)(acc + showAll(tailParam(i)(st)) + " ")

let recursive boxOwnedRun (i: Int) (st: Int -> Str) (acc: Str) =
    if i == 0
    then acc
    else
        boxOwnedRun(i - 1)(st)(acc + show(boxOwned(i)(st)) + " ")

let recursive someParamRun (i: Int) (st: Int -> Str) (acc: Str) =
    if i == 0
    then acc
    else
        someParamRun(i - 1)(st)(acc + show(someParam(i)(st)) + " ")

let seed (i: Int) =
    given (u: Int) -> tx(i + 7)

let seeds (i: Int) =
    given (u: Int) -> [tx(i + 7)]

let size s =
    s
    |> Ashes.Text.byteLength
    |> Ashes.Text.fromInt

Ashes.IO.print(tupleOwnedRun(9)(seed(50))("") + "/" + size(tupleParamRun(30)(seed(50))("")) + "/" + size(tupleRenamedRun(30)(seed(50))("")) + "/" + size(headOwnedRun(30)(seed(50))("")) + "/" + size(headParamRun(30)(seed(50))("")) + "/" + tailOwnedRun(5)(seeds(50))("") + "/" + size(tailParamRun(30)(seeds(50))("")) + "/" + size(boxOwnedRun(30)(seed(50))("")) + "/" + size(someParamRun(30)(seed(50))("")) + "/" + size(run(headParam)(30)(seed(50))("")) + "/" + size(runAll(tailOwned)(30)(seeds(50))("")))
