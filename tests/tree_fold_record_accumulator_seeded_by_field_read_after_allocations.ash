// A Map.foldLeft whose folder returns its accumulator or an updated copy holding a map field,
// seeded by a field read of a state record and stored back by a record update; the stored
// context is read after 1,000 further allocations.
// expect: 4 C!:B!:A!:base1 b2
type Def =
    | AliasDef(Str, Str)
    | OtherDef(Str)

type Ctx =
    | definitions: List(Def)
    | byName: MapTree(Str, Def)
    | maxId: Int

type Coverage =
    | ctx: Ctx
    | version: Int

type State =
    | coverage: Coverage
    | aliases: MapTree(Str, Str)

let addDef name target (context: Ctx) =
    (let definition = AliasDef(name)(target)
    in context with definitions = definition :: context.definitions, byName = Ashes.Collection.Map.setStr(name)(definition)(context.byName), maxId = context.maxId + 1)

let resolve (target: Str) =
    if Ashes.Text.byteLength(target) > 1
    then Some(target + "!")
    else None

let withAliasContext (state: State) =
    (let coverage = state.coverage
    in
        let context =
            Ashes.Collection.Map.foldLeft(given (context) ->
                given (name) ->
                    given (target) ->
                        match resolve(target) with
                            | Some(resolved) -> addDef(name + "!")(resolved)(context)
                            | None -> context)(coverage.ctx)(state.aliases)
        in state with coverage = (coverage with ctx = context, version = coverage.version + 1))

let recursive nameList definitions =
    match definitions with
        | [] -> ""
        | AliasDef(name, _target) :: rest -> name + ":" + nameList(rest)
        | OtherDef(name) :: rest -> name

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let byNameOf (context: Ctx) =
    match Ashes.Collection.Map.getStr("base")(context.byName) with
        | Some(OtherDef(value)) -> value
        | _ -> "?"

let run (n: Int) =
    (let seed = Ctx(definitions = [OtherDef("base" + Ashes.Text.fromInt(n))], byName = Ashes.Collection.Map.setStr("base")(OtherDef("b" + Ashes.Text.fromInt(n + 1)))(Ashes.Collection.Map.empty), maxId = 0)
    in
        let aliases =
            Ashes.Collection.Map.empty
            |> Ashes.Collection.Map.setStr("A")("I" + Ashes.Text.fromInt(n))
            |> Ashes.Collection.Map.setStr("B")("S" + Ashes.Text.fromInt(n))
            |> Ashes.Collection.Map.setStr("C")("L" + Ashes.Text.fromInt(n))
            |> Ashes.Collection.Map.setStr("D")("x")
        in
            let next = withAliasContext(State(coverage = Coverage(ctx = seed, version = 0), aliases = aliases))
            in
                let _churned = churn(1000)([])
                in
                    let coverage = next.coverage
                    in
                        let context = coverage.ctx
                        in
                            Ashes.Text.fromInt(Ashes.Collection.List.length(context.definitions)) + " " + nameList(context.definitions) + " " + byNameOf(context))

1
|> run
|> Ashes.IO.print
