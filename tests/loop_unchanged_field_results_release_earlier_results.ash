// expect: 2467265
type Span =
    | start: Int
    | end: Int

type Expr =
    | Lit(Int)
    | Name(Str)
    | Add(Expr, Expr)
    | At(Span, Expr)

type Ty =
    | TInt
    | TStr
    | TList(Ty)
    | TTuple(List(Ty))
    | TFun(Ty, Ty, Maybe(Ty))
    | TNamed(Int, Str, List(Ty))

type Request =
    | tail: Bool
    | transfers: Bool

type State =
    | count: Int
    | names: List(Str)
    | request: Request
    | seen: List(Expr)
    | tys: List(Ty)

type One =
    | st: State
    | temp: Int
    | ty: Ty
    | err: Maybe(Str)

type Many =
    | state: State
    | temps: List(Int)
    | types: List(Ty)
    | error: Maybe(Str)

let recursive findNamedField (name: Str) (fields: List((Str, Expr))) =
    match fields with
        | [] -> None
        | (candidate, expression) :: rest ->
            if name == candidate
            then Some(expression)
            else findNamedField(name)(rest)

let failed state error = Many(state = state, temps = [], types = [], error = Some(error))

let recursive rev (xs: List(Int)) acc =
    match xs with
        | [] -> acc
        | x :: rest -> rev(rest)(x :: acc)

let finish state reversedTemps reversedTypes = Many(state = state, temps = rev(reversedTemps)([]), types = reversedTypes, error = None)

type Fresh =
    | st: State
    | temp: Int

let freshTemp (state: State) = Fresh(st = (state with count = state.count + 1), temp = state.count)

let retainField (index: Int) (temp: Int) (state: State) =
    if index > 1
    then ((state with names = "r" :: state.names), temp + 100)
    else (state, temp)

let loadUnchanged index ty (state: State) reversedTemps reversedTypes =
    match freshTemp(state) with
        | Fresh { st = loadState, temp = temp } ->
            match retainField(index)(temp)(loadState) with
                | (retainedState, retainedTemp) -> Many(state = retainedState, temps = retainedTemp :: reversedTemps, types = ty :: reversedTypes, error = None)

let lowerExpr (expression: Expr) (state: State) =
    match expression with
        | Lit(n) -> One(st = State(count = state.count + n, names = state.names, request = state.request, seen = expression :: state.seen, tys = state.tys), temp = n, ty = TInt, err = None)
        | Name(s) -> One(st = State(count = state.count, names = s :: state.names, request = state.request, seen = state.seen, tys = state.tys), temp = 1, ty = TStr, err = None)
        | At(_span, Lit(n)) -> One(st = (state with seen = expression :: state.seen), temp = n, ty = TInt, err = None)
        | _ -> One(st = state, temp = 0, ty = TInt, err = Some("other"))

let isStr (ty: Ty) =
    match ty with
        | TStr -> true
        | _ -> false

let sameTy (a: Ty) (b: Ty) =
    match (a, b) with
        | (TInt, TInt) -> true
        | (TStr, TStr) -> true
        | (TList(_x), TList(_y)) -> true
        | _ -> false

let withRequest (request: Request) (state: State) = state with request = request

let lowerValue (request: Request) (ty: Ty) (expression: Expr) lower (state: State) =
    state
    |> withRequest((request with transfers = isStr(ty)))
    |> lower(expression)

let keepHead (request: Request) (managed: Bool) (expression: Expr) (lowered: One) =
    match (lowered, expression) with
        | (One { st = state, err = None }, At(_s, _e)) ->
            if request.tail && !managed
            then lowered with st = (state with count = state.count + 1)
            else lowered
        | _ -> lowered

let retainRead (request: Request) (managed: Bool) (expression: Expr) (lowered: One) =
    match expression with
        | Name(_n) ->
            if managed || request.tail
            then lowered with temp = lowered.temp + 1
            else lowered
        | _ -> lowered

let finishField expected reversedTemps reversedTypes (lowered: One) =
    match lowered with
        | One { st = s, err = Some(error) } -> failed(s)(error)
        | One { st = s, temp = temp, ty = ty, err = None } ->
            if sameTy(ty)(expected)
            then Many(state = s, temps = temp :: reversedTemps, types = ty :: reversedTypes, error = None)
            else failed(s)("type")

let handOver (expression: Expr) (ty: Ty) (hands: Bool) (lowered: Many) =
    match lowered with
        | Many { state = s, temps = temp :: _rest, error = None } ->
            if hands
            then lowered with state = (s with count = s.count + temp)
            else lowered
        | _ -> lowered

let recursive lowerFields fieldNames fieldTypes updates index hands (managed: Bool) (request: Request) lower reversedTemps reversedTypes state =
    match (fieldNames, fieldTypes) with
        | ([], []) -> finish(state)(reversedTemps)(reversedTypes)
        | (fieldName :: fieldRest, fieldType :: typeRest) ->
            let loweredField =
                match findNamedField(fieldName)(updates) with
                    | None -> loadUnchanged(index)(fieldType)(state)(reversedTemps)(reversedTypes)
                    | Some(expression) ->
                        state
                        |> lowerValue(request)(fieldType)(expression)(lower)
                        |> keepHead(request)(managed)(expression)
                        |> retainRead(request)(false)(expression)
                        |> finishField(fieldType)(reversedTemps)(reversedTypes)
                        |> handOver(expression)(fieldType)(hands)
            in
                match loweredField with
                    | Many { state = failedState, error = Some(error) } -> failed(failedState)(error)
                    | Many { state = nextState, temps = nextTemps, types = nextTypes, error = None } -> lowerFields(fieldRest)(typeRest)(updates)(index + 1)(hands)(managed)(request)(lower)(nextTemps)(nextTypes)(nextState)
        | _ -> failed(state)("arity")

let recursive sum (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> sum(rest)(acc + x)

let mkUpdates (n: Int) = [("b", Name("q" + Ashes.Text.fromInt(n))), ("e", At(Span(start = n, end = n + 1))(Lit(n * 10))), ("h", Lit(n))]

let run (n: Int) =
    lowerFields(["a", "b", "c", "d", "e", "f", "g", "h"])([TInt, TStr, TInt, TList(TInt), TInt, TStr, TInt, TInt])(mkUpdates(n))(0)(n > 2)(false)(Request(tail = true, transfers = false))(lowerExpr)([])([])(State(count = 0, names = [], request = Request(tail = false, transfers = false), seen = [], tys = [TNamed(n)("x")([])]))

let recursive churn (k: Int) (acc: List(Str)) =
    if k == 0
    then Ashes.Collection.List.length(acc)
    else churn(k - 1)("x" + Ashes.Text.fromInt(k) :: acc)

let recursive seenSum (seen: List(Expr)) (acc: Int) =
    match seen with
        | [] -> acc
        | At(Span { start = s, end = e }, Lit(v)) :: rest -> seenSum(rest)(acc + s + e + v)
        | Lit(v) :: rest -> seenSum(rest)(acc + v)
        | _ :: rest -> seenSum(rest)(acc + 1000)

let recursive nameChars (names: List(Str)) (acc: Int) =
    match names with
        | [] -> acc
        | name :: rest -> nameChars(rest)(acc + Ashes.Text.length(name) * 7)

let probe (n: Int) =
    match run(n) with
        | Many { state = State { seen = seen, names = names, count = count }, temps = temps, types = types } -> churn(1000)([]) + seenSum(seen)(0) + nameChars(names)(0) + count + Ashes.Collection.List.length(temps) * 100 + Ashes.Collection.List.length(types) * 10000

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n))

0
|> loop(30)
|> Ashes.Text.fromInt
|> Ashes.IO.print
