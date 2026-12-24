// expect: 301129 t396.
// expect: 301425 t396!
// expect: 302999 t405;t405+
// expect: 302329 t390. t396!
// expect: 301809 t396. 
// expect: 301129 t396. t346.#t296.#t246.#t196.#t146.#t900;t909
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let sf f = f(Unit)

let mk i =
    if i % 4 == 3
    then []
    else [cl(tx(i)), cl(tx(i + 9))]

let show v = Ashes.Text.join(";")(Ashes.Collection.List.map(sf)(v))

let mks i =
    if i % 5 > 1
    then []
    else [mk(i), mk(i + 100), mk(i + 200)]

let recursive fill i acc =
    if i == 0
    then acc
    else fill(i - 1)(tx(i) :: acc)

let churn n = Ashes.Collection.List.length(fill(n)([]))

let part (x: List(Unit -> Str)) =
    match x with
        | f :: _ ->
            [given (u: Unit) -> f(Unit) + "."]
        | [] -> []

let whole (x: List(Unit -> Str)) =
    given (u: Unit) -> show(x)

let wrap (x: List(Unit -> Str)) =
    match x with
        | f :: _ ->
            given (u: Unit) -> f(Unit) + "!"
        | [] ->
            given (u: Unit) -> "none"

let recursive state (i: Int) (n: Int) (sum: Int) st =
    if i == n
    then Ashes.Text.fromInt(sum) + " " + show(st)
    else
        match mks(i) with
            | _ :: x :: _ -> state(i + 1)(n)(sum + churn(1000) + Ashes.Text.byteLength(show(st)))(part(x))
            | _ -> state(i + 1)(n)(sum + churn(1000) + Ashes.Text.byteLength(show(st)))(st)

let recursive capture (i: Int) (n: Int) (sum: Int) k =
    if i == n
    then Ashes.Text.fromInt(sum) + " " + k(Unit)
    else
        match mks(i) with
            | _ :: x :: _ -> capture(i + 1)(n)(sum + churn(1000) + Ashes.Text.byteLength(k(Unit)))(wrap(x))
            | _ -> capture(i + 1)(n)(sum + churn(1000) + Ashes.Text.byteLength(k(Unit)))(k)

let recursive inner (i: Int) (n: Int) (sum: Int) st =
    if i == n
    then Ashes.Text.fromInt(sum) + " " + show(st)
    else
        match mks(i) with
            | _ :: (_ :: g :: _) :: _ ->
                inner(i + 1)(n)(sum + churn(1000) + Ashes.Text.byteLength(show(st)))([g, given (u: Unit) -> g(Unit) + "+"])
            | _ -> inner(i + 1)(n)(sum + churn(1000) + Ashes.Text.byteLength(show(st)))(st)

let recursive both (i: Int) (n: Int) (sum: Int) st k =
    if i == n
    then Ashes.Text.fromInt(sum) + " " + show(st) + " " + k(Unit)
    else
        match mks(i) with
            | _ :: x :: _ ->
                if i % 10 == 0
                then both(i + 1)(n)(sum + churn(1000) + Ashes.Text.byteLength(show(st)))(part(x))(k)
                else both(i + 1)(n)(sum + churn(1000) + Ashes.Text.byteLength(k(Unit)))(st)(wrap(x))
            | _ -> both(i + 1)(n)(sum + churn(1000) + Ashes.Text.byteLength(show(st) + k(Unit)))(st)(k)

let recursive moved (i: Int) (n: Int) (sum: Int) st k =
    if i == n
    then Ashes.Text.fromInt(sum) + " " + show(st) + " " + k(Unit)
    else
        match mks(i) with
            | _ :: x :: _ ->
                if i % 10 == 0
                then moved(i + 1)(n)(sum + churn(1000) + Ashes.Text.byteLength(show(st)))(part(x))(k)
                else moved(i + 1)(n)(sum + churn(1000) + Ashes.Text.byteLength(k(Unit)))(part(x))(whole(st))
            | _ -> moved(i + 1)(n)(sum + churn(1000) + Ashes.Text.byteLength(show(st) + k(Unit)))(st)(k)

let recursive kept (i: Int) (n: Int) (sum: Int) st acc =
    if i == n
    then Ashes.Text.fromInt(sum) + " " + show(st) + " " + Ashes.Text.join("#")(Ashes.Collection.List.map(show)(acc))
    else
        match mks(i) with
            | _ :: x :: _ ->
                if i % 50 == 0
                then kept(i + 1)(n)(sum + churn(1000) + Ashes.Text.byteLength(show(st)))(part(x))(st :: acc)
                else kept(i + 1)(n)(sum + churn(1000) + Ashes.Text.byteLength(show(st)))(part(x))(acc)
            | _ -> kept(i + 1)(n)(sum + churn(1000) + Ashes.Text.byteLength(show(st)))(st)(acc)

Ashes.IO.print(Ashes.Text.join("\n")([state(0)(300)(0)(mk(900)), capture(0)(300)(0)(cl("first")), inner(0)(300)(0)(mk(900)), both(0)(300)(0)(mk(900))(cl("first")), moved(0)(300)(0)(mk(900))(cl("first")), kept(0)(300)(0)(mk(900))([])]))
